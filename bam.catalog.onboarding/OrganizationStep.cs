using Bam.Protocol.Data;
using Bam.Protocol.Data.Profile;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Sets up the customer's organization, claim first (threeheadz-tracker#94, revision 13, step 1): it chooses the
/// tenant id, claims the handle with it (one conditional write; the claim is the only proof of ownership), records
/// the listing answer, then registers the organization. Resume adopts only a claim naming this order. A corrected order
/// (<see cref="OnboardingOrder.Corrects"/>) takes back a handle held for the order it corrects, with a new tenant id.
/// Before anything is written it refuses a handle that isn't a host label, one reserved for our own names, a retired
/// one, one another organization or claim holds, and a listed order with no reference to where the customer agreed.
/// Undo removes only what this step recorded; its names are held by the run first and stay held.
/// </summary>
public sealed class OrganizationStep : IOnboardingStep, INameHoldingStep
{
    /// <summary>The prefix of the organization this step registered.</summary>
    public const string CreatedPrefix = "organization:";

    /// <summary>The prefix of the listing answer this step recorded.</summary>
    public const string ListingPrefix = "listing:";

    private readonly IProfileManager _profiles;
    private readonly ICatalogSource _catalog;
    private readonly CatalogRules _rules;
    private readonly INameClaims _claims;
    private readonly IListingAnswers _answers;

    /// <summary>Makes the step.</summary>
    /// <param name="profiles">Where organizations are registered.</param>
    /// <param name="catalog">The catalog, for its reserved names.</param>
    /// <param name="rules">The catalog's rules.</param>
    /// <param name="claims">The name claims (bam.protocol#356).</param>
    /// <param name="answers">Where listing answers are stored.</param>
    internal OrganizationStep(IProfileManager profiles, ICatalogSource catalog, CatalogRules rules, INameClaims claims, IListingAnswers answers)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _claims = claims ?? throw new ArgumentNullException(nameof(claims));
        _answers = answers ?? throw new ArgumentNullException(nameof(answers));
    }

    /// <inheritdoc />
    public string Name => "organization";

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        ClaimPlan plan = Plan(order, resuming);
        List<string> changes = new List<string>
        {
            NameClaimSteps.Describe(plan, $"Claim the name {order.OrganizationHandle} for {order.Key} with a new tenant id."),
            order.Listing == OnboardingListing.Listed
                ? $"Record the listing answer: listed (agreed: {order.ListingReference})."
                : $"Record the listing answer: unlisted{(string.IsNullOrWhiteSpace(order.ListingReference) ? string.Empty : $" ({order.ListingReference})")}.",
        };
        changes.Add(plan.Kind == ClaimPlanKind.Adopt && Find(order.OrganizationHandle) is not null
            ? $"The organization {order.OrganizationHandle} is already registered by this order."
            : $"Register the organization {order.OrganizationHandle} ({order.Name}).");
        return changes;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming)
    {
        ClaimPlan plan = Plan(order, resuming);
        string tenantId = plan.Kind == ClaimPlanKind.Adopt ? plan.Current!.TenantId : NameClaimSteps.NewTenantId();
        List<string> created = new List<string>();
        string? refused = NameClaimSteps.Apply(_claims, plan, NameKind.Organization, tenantId, order);
        if (refused is not null)
        {
            throw new OnboardingStepException(refused, created);
        }
        created.Add(OnboardingCreated.TenantPrefix + tenantId);
        created.Add(OnboardingCreated.ClaimPrefix + order.OrganizationHandle);
        try
        {
            _answers.Record(new ListingAnswerData
            {
                TenantId = tenantId,
                Answer = order.Listing!.Value.ToString(),
                RecordedUtc = DateTime.UtcNow,
                RecordedBy = order.AppliedBy ?? string.Empty,
                Reference = order.ListingReference,
            });
            created.Add(ListingPrefix + tenantId);
            if (Find(order.OrganizationHandle) is null)
            {
                // TODO: register it with tenantId once RegisterOrganization goes through the claim and takes the
                // tenant id (bam.protocol#356, story 2; framework's tenancy revision). Today the profile store keys it
                // on the handle, and the claim carries the tenant id.
                _profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = order.OrganizationHandle, Name = order.Name });
            }
            created.Add(CreatedPrefix + order.OrganizationHandle);
        }
        catch (Exception ex)
        {
            throw new OnboardingStepException($"The organization {order.OrganizationHandle} couldn't be set up: {ex.Message}", created, ex);
        }
        return created;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refuses while the claim carries a live mark other than published, or no longer belongs to this tenant and
    /// order. TODO: also refuse, before any step is undone, when the profile store holds people or records for the
    /// organization; that needs a check in bam.protocol that deletes nothing (a follow-up to bam.protocol#345).
    /// </remarks>
    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.CanUndo(_claims, order, created);

    /// <inheritdoc />
    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        foreach (string handle in OnboardingCreated.Values(created, CreatedPrefix))
        {
            // Refused by the store while the organization holds people or records (bam.protocol#341); the undo stops
            // here and says so.
            if (Find(handle) is not null)
            {
                _profiles.RemoveOrganization(handle);
            }
        }
        foreach (string tenantId in OnboardingCreated.Values(created, ListingPrefix))
        {
            _answers.Remove(tenantId);
        }
    }

    NameUndoOutcome INameHoldingStep.HoldNames(OnboardingOrder order, IReadOnlyList<string> created, string undoId) => NameClaimSteps.Hold(_claims, order, created, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.BeginUndoRemoval(OnboardingOrder order, IReadOnlyList<string> created, string undoId) => NameClaimSteps.BeginUndoRemoval(_claims, created, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.FinishUndo(OnboardingOrder order, IReadOnlyList<string> created, string undoId) => NameClaimSteps.FinishUndo(_claims, created, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.UnholdNames(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.Unhold(_claims, order, created);

    private ClaimPlan Plan(OnboardingOrder order, bool resuming)
    {
        CheckName(order);
        if (_profiles.IsRetiredOrganizationHandle(order.OrganizationHandle))
        {
            throw new OnboardingRefusedException($"The handle {order.OrganizationHandle} is retired.");
        }
        ClaimPlan plan = NameClaimSteps.Plan(_claims, order.OrganizationHandle, order, $"The handle {order.OrganizationHandle} is already taken by another organization.");
        if (plan.Kind != ClaimPlanKind.Adopt && Find(order.OrganizationHandle) is not null)
        {
            // An organization registered before claims existed, or after this run stopped: nothing proves this order made it.
            throw new OnboardingRefusedException(resuming
                ? $"The organization {order.OrganizationHandle} exists, and nothing proves this order made it. Check it by hand before resuming."
                : $"The handle {order.OrganizationHandle} is already taken by another organization.");
        }
        return plan;
    }

    private void CheckName(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (!HostLabel.TryParse(order.OrganizationHandle, out HostLabel label))
        {
            throw new OnboardingRefusedException($"The handle '{order.OrganizationHandle}' can't be part of a host name: use 1 to {HostLabel.MaximumLength} lower-case letters, digits and hyphens, with no hyphen at either end.");
        }
        if (label.IsReservedForOrganizations || _rules.ReservedNames(_catalog.Load()).Contains(label.Value))
        {
            throw new OnboardingRefusedException($"The handle {label} is reserved for our own names.");
        }
        if (string.IsNullOrWhiteSpace(order.Name))
        {
            throw new OnboardingRefusedException("The order has no organization name.");
        }
        if (order.Listing == OnboardingListing.Listed && string.IsNullOrWhiteSpace(order.ListingReference))
        {
            throw new OnboardingRefusedException("A listed order needs a reference to where the customer agreed (an email's date, a form's id).");
        }
    }

    // FindOrganizationByHandle returns null for an unknown handle despite its signature.
    private OrganizationData? Find(string handle) => _profiles.FindOrganizationByHandle(handle);
}
