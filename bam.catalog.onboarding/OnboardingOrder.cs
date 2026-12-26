namespace Bam.Catalog.Onboarding;

/// <summary>
/// What Three Headz staff ask for when they set up a customer (threeheadz-tracker#94). It names things by handle and
/// holds no secret: a value such as an API key is named by its key and installed through the secrets hand-off, never
/// written here or into the ledger.
/// </summary>
public sealed record OnboardingOrder
{
    /// <summary>The organization's handle, which becomes the first part of its host names (contoso.whoiam.is).</summary>
    public string OrganizationHandle { get; init; } = string.Empty;

    /// <summary>The organization's display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The default brand's display name; the organization's name when left out.</summary>
    public string? Brand { get; init; }

    /// <summary>The bundle the organization subscribes to. Leave it out and list <see cref="Applications"/> instead.</summary>
    public string? BundleHandle { get; init; }

    /// <summary>The applications to set up when there is no bundle.</summary>
    public IReadOnlyList<string> Applications { get; init; } = Array.Empty<string>();

    /// <summary>The level the customer is set up at: dev, test or prod.</summary>
    public CatalogLevel Level { get; init; } = CatalogLevel.Dev;

    /// <summary>The customer's first administrator, invited by a later step.</summary>
    public string? AdministratorEmail { get; init; }

    /// <summary>The ledger's key for this order: one run per organization and level.</summary>
    public string Key => $"{OrganizationHandle}@{Level.ToString().ToLowerInvariant()}";
}
