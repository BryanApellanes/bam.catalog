using System.Security.Cryptography;
using System.Text;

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

    /// <summary>The organization's other brands, each with the applications it wants a host for (seattlesbest.whoiam.is).</summary>
    public IReadOnlyList<OnboardingBrand> Brands { get; init; } = Array.Empty<OnboardingBrand>();

    /// <summary>
    /// Whether the customer agreed to appear in public certificate logs. Required, with no default: an order that
    /// leaves it out is refused, and an unlisted customer gets no host containing its name, at any level.
    /// </summary>
    public OnboardingListing? Listing { get; init; }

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

    /// <summary>
    /// A hash of what the order asks for, stored with every ledger entry, so applying or resuming the same key with
    /// different contents is refused. The administrator's address goes in only as its own hash.
    /// </summary>
    public string ContentHash
    {
        get
        {
            StringBuilder text = new StringBuilder();
            void Line(string name, string? value) => text.Append(name).Append('=').Append(value ?? string.Empty).Append('\n');
            Line("organization", OrganizationHandle);
            Line("name", Name);
            Line("brand", Brand);
            foreach (OnboardingBrand brand in Brands.OrderBy(b => b.Handle, StringComparer.Ordinal))
            {
                Line("brand:" + brand.Handle, brand.Name + "|" + string.Join(",", brand.Applications.OrderBy(a => a, StringComparer.Ordinal)));
            }
            Line("listing", Listing?.ToString());
            Line("bundle", BundleHandle);
            Line("applications", string.Join(",", Applications.OrderBy(a => a, StringComparer.Ordinal)));
            Line("level", Level.ToString());
            Line("administrator", AdministratorEmail is null ? null : Hash(AdministratorEmail.Trim().ToLowerInvariant()));
            return Hash(text.ToString());
        }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>Whether a customer may appear in public certificate logs (threeheadz-tracker#94, revision 9).</summary>
public enum OnboardingListing
{
    /// <summary>The customer agreed: its hosts carry its name.</summary>
    Listed,

    /// <summary>The customer didn't agree: no host contains its name, at any level.</summary>
    Unlisted,
}

/// <summary>One of an organization's brands in an order.</summary>
public sealed record OnboardingBrand
{
    /// <summary>The brand's handle, which becomes the first part of its host names.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The brand's display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The applications the brand wants a host for.</summary>
    public IReadOnlyList<string> Applications { get; init; } = Array.Empty<string>();
}
