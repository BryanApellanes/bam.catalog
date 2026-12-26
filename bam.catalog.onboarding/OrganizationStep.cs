using Bam.Protocol.Data;
using Bam.Protocol.Data.Profile;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Registers the customer's organization (threeheadz-tracker#94, step 1). Before anything is written it refuses a
/// handle that isn't a host label, one reserved for our own names (<see cref="HostLabel"/>,
/// <see cref="CatalogRules.ReservedNames"/>), and one another organization already holds. Undo removes only an
/// organization this step created, and the profile store refuses one that holds anyone's data.
/// </summary>
public sealed class OrganizationStep : IOnboardingStep
{
    /// <summary>The prefix of what this step records as created.</summary>
    public const string CreatedPrefix = "organization:";

    private readonly IProfileManager _profiles;
    private readonly ICatalogSource _catalog;
    private readonly CatalogRules _rules;

    /// <summary>Makes the step.</summary>
    /// <param name="profiles">Where organizations are registered.</param>
    /// <param name="catalog">The catalog, for its reserved names.</param>
    /// <param name="rules">The catalog's rules.</param>
    public OrganizationStep(IProfileManager profiles, ICatalogSource catalog, CatalogRules rules)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    }

    /// <inheritdoc />
    public string Name => "organization";

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        CheckName(order);
        OrganizationData? existing = Find(order.OrganizationHandle);
        if (existing is null)
        {
            return new[] { $"Register the organization {order.OrganizationHandle} ({order.Name})." };
        }
        if (resuming)
        {
            // TODO: adopt it only when the name claim (bam.protocol, framework's name-claims story) says this order
            // claimed it and the ledger holds its TenantId. A matching handle and name prove nothing: someone else may
            // have registered it after this run stopped (threeheadz-tracker#94 revision 9, Name claims).
            throw new OnboardingRefusedException($"The organization {order.OrganizationHandle} exists, and nothing proves this order made it. Check it by hand before resuming.");
        }
        throw new OnboardingRefusedException($"The handle {order.OrganizationHandle} is already taken by another organization.");
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming)
    {
        Preview(order, resuming);
        string created = CreatedPrefix + order.OrganizationHandle;
        _profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = order.OrganizationHandle, Name = order.Name });
        return new[] { created };
    }

    /// <inheritdoc />
    /// <remarks>
    /// TODO: refuse here, before any step is undone, when the organization holds people or records. Today only the
    /// profile store's delete refuses, which runs last, after later steps were undone. It needs a check in
    /// bam.protocol that deletes nothing (a follow-up to bam.protocol#345).
    /// </remarks>
    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => null;

    /// <inheritdoc />
    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        foreach (string handle in created.Where(item => item.StartsWith(CreatedPrefix, StringComparison.Ordinal)).Select(item => item.Substring(CreatedPrefix.Length)))
        {
            // Refused by the store while the organization holds people or records (bam.protocol#341); the undo stops
            // here and says so.
            _profiles.RemoveOrganization(handle);
        }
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
    }

    // FindOrganizationByHandle returns null for an unknown handle despite its signature.
    private OrganizationData? Find(string handle) => _profiles.FindOrganizationByHandle(handle);
}
