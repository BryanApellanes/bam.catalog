using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// What the owner asks for when they set up a customer (threeheadz-tracker#94, revision 13). It names things by handle
/// and holds no secret. Its contents are <see cref="Normalised"/> and hashed (<see cref="ContentHash"/>); the ledger
/// keeps both, so undo needs only the <see cref="Key"/>. The administrator's address, <see cref="Corrects"/> and
/// <see cref="AppliedBy"/> are not contents.
/// </summary>
public sealed record OnboardingOrder
{
    /// <summary>The organization's handle, which becomes the first part of its host names (contoso.whoiam.is).</summary>
    public string OrganizationHandle { get; init; } = string.Empty;

    /// <summary>The organization's display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The default brand's display name; the organization's name when left out.</summary>
    public string? Brand { get; init; }

    /// <summary>The organization's other brands, each with the applications it wants a host for (fourthcoffee.whoiam.is).</summary>
    public IReadOnlyList<OnboardingBrand> Brands { get; init; } = Array.Empty<OnboardingBrand>();

    /// <summary>
    /// Whether the customer agreed to appear in public certificate logs. Required, with no default: an order that
    /// leaves it out is refused, and an unlisted customer gets no host containing its name, at any level.
    /// </summary>
    public OnboardingListing? Listing { get; init; }

    /// <summary>Where the customer agreed or answered (an email's date, a form's id), never the agreement's text. Required when listed.</summary>
    public string? ListingReference { get; init; }

    /// <summary>The bundle the organization subscribes to. Leave it out and list <see cref="Applications"/> instead.</summary>
    public string? BundleHandle { get; init; }

    /// <summary>The applications to set up when there is no bundle.</summary>
    public IReadOnlyList<string> Applications { get; init; } = Array.Empty<string>();

    /// <summary>Domains the customer owns, each for one application. Each becomes a pending proof, never a host row.</summary>
    public IReadOnlyList<OnboardingCustomerDomain> CustomerDomains { get; init; } = Array.Empty<OnboardingCustomerDomain>();

    /// <summary>The level the customer is set up at: dev, test or prod.</summary>
    public CatalogLevel Level { get; init; } = CatalogLevel.Dev;

    /// <summary>The customer's first administrator, invited by a later step. Not part of the contents.</summary>
    public string? AdministratorEmail { get; init; }

    /// <summary>
    /// The order key this order corrects (<c>bam onboard apply --corrects contoso@dev</c>): names held for that order
    /// are taken back with a new tenant id. Not part of the contents.
    /// </summary>
    public string? Corrects { get; init; }

    /// <summary>Who is applying it: the owner's account id. The run sets it; not part of the contents.</summary>
    public string? AppliedBy { get; init; }

    /// <summary>The ledger's key for this order: one run per organization and level.</summary>
    public string Key => KeyFor(OrganizationHandle, Level);

    /// <summary>The order key for a handle at a level.</summary>
    /// <param name="organizationHandle">The organization's handle.</param>
    /// <param name="level">The level.</param>
    /// <returns><c>handle@level</c>.</returns>
    public static string KeyFor(string organizationHandle, CatalogLevel level) => $"{organizationHandle}@{level.ToString().ToLowerInvariant()}";

    /// <summary>
    /// The order's contents in one stable form: lists sorted, the administrator's address, <see cref="Corrects"/> and
    /// <see cref="AppliedBy"/> left out. The ledger stores it, so undo works from the order key alone.
    /// </summary>
    public string Normalised => JsonSerializer.Serialize(new NormalisedOrder(
        OrganizationHandle,
        Name,
        Brand,
        (Brands ?? Array.Empty<OnboardingBrand>())
            .OrderBy(brand => brand.Handle, StringComparer.Ordinal)
            .Select(brand => new NormalisedBrand(brand.Handle, brand.Name, (brand.Applications ?? Array.Empty<string>()).OrderBy(application => application, StringComparer.Ordinal).ToList()))
            .ToList(),
        Listing,
        ListingReference,
        BundleHandle,
        (Applications ?? Array.Empty<string>()).OrderBy(application => application, StringComparer.Ordinal).ToList(),
        (CustomerDomains ?? Array.Empty<OnboardingCustomerDomain>())
            .OrderBy(domain => domain.Host, StringComparer.Ordinal)
            .ThenBy(domain => domain.Application, StringComparer.Ordinal)
            .Select(domain => new NormalisedDomain(domain.Host, domain.Application))
            .ToList(),
        Level), Json);

    /// <summary>
    /// A hash of <see cref="Normalised"/>, stored with every ledger entry, so applying or resuming the same key with
    /// different contents is refused. The administrator's address isn't in it.
    /// </summary>
    public string ContentHash => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalised))).ToLowerInvariant();

    /// <summary>Rebuilds an order from what <see cref="Normalised"/> gave, as undo does from the ledger.</summary>
    /// <param name="normalised">The stored text.</param>
    /// <returns>The order, with no administrator's address, <see cref="Corrects"/> or <see cref="AppliedBy"/>.</returns>
    /// <exception cref="OnboardingRefusedException">The stored text can't be read.</exception>
    public static OnboardingOrder FromNormalised(string normalised)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalised);
        NormalisedOrder? stored;
        try
        {
            stored = JsonSerializer.Deserialize<NormalisedOrder>(normalised, Json);
        }
        catch (JsonException ex)
        {
            throw new OnboardingRefusedException($"The stored order can't be read: {ex.Message}");
        }
        if (stored is null)
        {
            throw new OnboardingRefusedException("The stored order is empty.");
        }
        return new OnboardingOrder
        {
            OrganizationHandle = stored.OrganizationHandle,
            Name = stored.Name,
            Brand = stored.Brand,
            Brands = stored.Brands.Select(brand => new OnboardingBrand { Handle = brand.Handle, Name = brand.Name, Applications = brand.Applications }).ToList(),
            Listing = stored.Listing,
            ListingReference = stored.ListingReference,
            BundleHandle = stored.BundleHandle,
            Applications = stored.Applications,
            CustomerDomains = stored.CustomerDomains.Select(domain => new OnboardingCustomerDomain(domain.Host, domain.Application)).ToList(),
            Level = stored.Level,
        };
    }

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    private sealed record NormalisedOrder(
        string OrganizationHandle,
        string Name,
        string? Brand,
        List<NormalisedBrand> Brands,
        OnboardingListing? Listing,
        string? ListingReference,
        string? BundleHandle,
        List<string> Applications,
        List<NormalisedDomain> CustomerDomains,
        CatalogLevel Level);

    private sealed record NormalisedBrand(string Handle, string Name, List<string> Applications);

    private sealed record NormalisedDomain(string Host, string Application);
}

/// <summary>Whether a customer may appear in public certificate logs (threeheadz-tracker#94, revision 13). There is no default.</summary>
public enum OnboardingListing
{
    /// <summary>The customer agreed: its hosts may carry its name.</summary>
    Listed,

    /// <summary>The customer didn't agree, or didn't answer: no host contains its name, at any level.</summary>
    Unlisted,
}

/// <summary>One of an organization's brands in an order.</summary>
public sealed record OnboardingBrand
{
    /// <summary>The brand's handle, which becomes the first part of its host names.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The brand's display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The <c>named-host</c> applications the brand wants a host for.</summary>
    public IReadOnlyList<string> Applications { get; init; } = Array.Empty<string>();
}

/// <summary>A domain the customer owns, for one application: www.geminisunshine.com for site-host.</summary>
/// <param name="Host">The full host name, lower case.</param>
/// <param name="Application">The application it reaches.</param>
public sealed record OnboardingCustomerDomain(string Host, string Application);
