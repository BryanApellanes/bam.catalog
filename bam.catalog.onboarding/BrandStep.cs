using Bam.Data.Repositories;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Claims each brand's name for the organization's tenant and saves the brands (threeheadz-tracker#94, revision 13,
/// step 2). Organizations and brands share one list of names, so a brand name another customer holds is refused. The
/// default brand, named after the organization, uses the organization's own claim. A corrected order takes back brand
/// names held for the order it corrects, even under a corrected organization handle. Undo removes only the brands this
/// step saved; its names are held by the run first and stay held.
/// </summary>
public sealed class BrandStep : IOnboardingStep, INameHoldingStep, IJournaledStep, IUndoTenant
{
    /// <summary>The prefix of a brand this step saved.</summary>
    public const string CreatedPrefix = "brand:";

    private readonly ICatalogSource _catalog;
    private readonly CatalogRules _rules;
    private readonly INameClaims _claims;
    private readonly IRepository _repository;

    /// <summary>Makes the step.</summary>
    /// <param name="catalog">The catalog, for its reserved names.</param>
    /// <param name="rules">The catalog's rules.</param>
    /// <param name="claims">The name claims (bam.protocol#356).</param>
    /// <param name="repository">Where brands are saved.</param>
    internal BrandStep(ICatalogSource catalog, CatalogRules rules, INameClaims claims, IRepository repository)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _claims = claims ?? throw new ArgumentNullException(nameof(claims));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    /// <inheritdoc />
    public string Name => "brands";

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        List<string> changes = new List<string> { $"Save the default brand {order.OrganizationHandle} ({order.Brand ?? order.Name})." };
        foreach ((OnboardingBrand brand, ClaimPlan plan) in Plans(order))
        {
            changes.Add(NameClaimSteps.Describe(plan, $"Claim the brand name {brand.Handle} for this order's tenant."));
            changes.Add($"Save the brand {brand.Handle} ({brand.Name}).");
        }
        return changes;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming) => Apply(order, resuming, NoJournal.Instance);

    /// <inheritdoc />
    IReadOnlyList<string> IJournaledStep.Apply(OnboardingOrder order, bool resuming, IOnboardingJournal journal) => Apply(order, resuming, journal);

    private IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming, IOnboardingJournal journal)
    {
        List<(OnboardingBrand Brand, ClaimPlan Plan)> plans = Plans(order);
        List<string> created = new List<string>();
        NameClaim? organization = NameClaimSteps.OwnedByOrder(_claims, order.OrganizationHandle, order, out bool answered);
        if (!answered)
        {
            throw new OnboardingStepException($"The name claims didn't answer for {order.OrganizationHandle}, so whether this order holds its claim is unknown. Run apply again.", created);
        }
        if (organization is null)
        {
            throw new OnboardingStepException($"This order holds no claim on {order.OrganizationHandle}; the organization step must run first.", created);
        }
        string tenantId = organization.TenantId;
        journal.Intend(OnboardingCreated.TenantPrefix + tenantId);
        created.Add(OnboardingCreated.TenantPrefix + tenantId);
        foreach ((OnboardingBrand brand, ClaimPlan plan) in plans)
        {
            journal.Intend(OnboardingCreated.ClaimPrefix + brand.Handle);
            string? refused = NameClaimSteps.Apply(_claims, plan, NameKind.Brand, tenantId, order);
            if (refused is not null)
            {
                throw new OnboardingStepException(refused, created);
            }
            created.Add(OnboardingCreated.ClaimPrefix + brand.Handle);
        }
        try
        {
            Save(new BrandData { Handle = order.OrganizationHandle, TenantId = tenantId, Name = order.Brand ?? order.Name, IsDefault = true }, created, journal);
            foreach ((OnboardingBrand brand, ClaimPlan _) in plans)
            {
                Save(new BrandData { Handle = brand.Handle, TenantId = tenantId, Name = brand.Name, IsDefault = false }, created, journal);
            }
        }
        catch (Exception ex)
        {
            throw new OnboardingStepException($"A brand couldn't be saved: {ex.Message}", created, ex);
        }
        return created;
    }

    /// <inheritdoc />
    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.CanUndo(_claims, order, created, true);

    /// <inheritdoc />
    string? INameHoldingStep.CanUndo(OnboardingOrder order, IReadOnlyList<string> created, bool confirmed) => NameClaimSteps.CanUndo(_claims, order, created, confirmed);

    /// <inheritdoc />
    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        UndoTenantChoice tenant = NameClaimSteps.UndoTenant(_claims, order, created);
        if (tenant.Refusal is not null)
        {
            throw new InvalidOperationException($"The brands can't be removed: {tenant.Refusal}.");
        }
        string? tenantId = tenant.TenantId;
        foreach (string handle in OnboardingCreated.Values(created, CreatedPrefix))
        {
            foreach (BrandData row in Rows(handle).Where(row => row.TenantId == tenantId).ToList())
            {
                if (!_repository.Delete(row))
                {
                    throw new InvalidOperationException($"The store refused to remove the brand {handle}.");
                }
            }
        }
    }

    NameUndoOutcome INameHoldingStep.HoldNames(OnboardingOrder order, IReadOnlyList<string> created, bool confirmed, string undoId) => NameClaimSteps.Hold(_claims, order, created, confirmed, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.BeginUndoRemoval(OnboardingOrder order, IReadOnlyList<string> created, string undoId) => NameClaimSteps.BeginUndoRemoval(_claims, created, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.FinishUndo(OnboardingOrder order, IReadOnlyList<string> created, string undoId) => NameClaimSteps.FinishUndo(_claims, created, undoId);

    /// <inheritdoc />
    NameUndoOutcome INameHoldingStep.UnholdNames(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.Unhold(_claims, order, created);

    /// <inheritdoc />
    IReadOnlyList<string> INameHoldingStep.HeldNames(IReadOnlyList<string> created, string undoId) => NameClaimSteps.HeldNames(_claims, created, undoId);

    /// <inheritdoc />
    UndoTenantChoice IUndoTenant.UndoTenant(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.UndoTenant(_claims, order, created);

    private void Save(BrandData brand, List<string> created, IOnboardingJournal journal)
    {
        BrandData? existing = Rows(brand.Handle).FirstOrDefault();
        if (existing is not null && existing.TenantId != brand.TenantId)
        {
            throw new InvalidOperationException($"The brand {brand.Handle} belongs to another organization.");
        }
        if (existing is null)
        {
            journal.Intend(CreatedPrefix + brand.Handle);
        }
        if (existing is null && _repository.Create(brand) is null)
        {
            throw new InvalidOperationException($"The store refused the brand {brand.Handle}: {_repository.LastException?.Message ?? "no reason given"}");
        }
        created.Add(CreatedPrefix + brand.Handle);
    }

    private List<(OnboardingBrand Brand, ClaimPlan Plan)> Plans(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        IReadOnlySet<string> reserved = _rules.ReservedNames(_catalog.Load());
        List<OnboardingBrand> brands = (order.Brands ?? Array.Empty<OnboardingBrand>()).ToList();
        List<string> repeated = brands.GroupBy(brand => brand.Handle, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new OnboardingRefusedException($"The order lists the brand {string.Join(", ", repeated)} more than once.");
        }
        List<(OnboardingBrand, ClaimPlan)> plans = new List<(OnboardingBrand, ClaimPlan)>();
        foreach (OnboardingBrand brand in brands)
        {
            if (!HostLabel.TryParse(brand.Handle, out HostLabel label))
            {
                throw new OnboardingRefusedException($"The handle '{brand.Handle}' can't be part of a host name.");
            }
            if (label.IsReservedForOrganizations || reserved.Contains(label.Value))
            {
                throw new OnboardingRefusedException($"The brand name {label} is reserved for our own names.");
            }
            if (brand.Handle == order.OrganizationHandle)
            {
                throw new OnboardingRefusedException($"The brand {brand.Handle} has the organization's own handle; that's the default brand.");
            }
            if (string.IsNullOrWhiteSpace(brand.Name))
            {
                throw new OnboardingRefusedException($"The brand {brand.Handle} has no name.");
            }
            plans.Add((brand, NameClaimSteps.Plan(_claims, brand.Handle, order, $"The name {brand.Handle} is already taken.")));
        }
        return plans;
    }

    private IEnumerable<BrandData> Rows(string handle) =>
        _repository.Query<BrandData>((Func<BrandData, bool>)(row => row.Handle == handle));
}
