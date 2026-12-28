using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// A name the public knows, owned by one organization (threeheadz-tracker#94). Every organization gets a default brand
/// named after itself. Brands are never tenants.
/// </summary>
public class BrandData : KeyedAuditRepoData
{
    /// <summary>The brand's handle, unique across organizations and brands.</summary>
    [CompositeKey]
    public string Handle { get; set; } = string.Empty;

    /// <summary>The organization that owns it, by its opaque tenant id.</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>The name the public knows.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>True for the organization's default brand.</summary>
    public bool IsDefault { get; set; }
}

/// <summary>
/// A brand applied to an application: how it looks, never who may use it. The branding step (bam.sites#293) fills it;
/// its theme values are validated there, like <c>AccountTheme</c>.
/// </summary>
public class BrandingData : KeyedAuditRepoData
{
    /// <summary>The branding's handle.</summary>
    [CompositeKey]
    public string Handle { get; set; } = string.Empty;

    /// <summary>The organization that owns the brand.</summary>
    public string OrganizationHandle { get; set; } = string.Empty;

    /// <summary>The brand.</summary>
    public string BrandHandle { get; set; } = string.Empty;

    /// <summary>The application it brands.</summary>
    public string ApplicationHandle { get; set; } = string.Empty;

    /// <summary>The name shown in the application.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The logo's address, if any.</summary>
    public string? LogoUrl { get; set; }

    /// <summary>The main colour, as #rrggbb.</summary>
    public string? PrimaryColour { get; set; }

    /// <summary>The second colour, as #rrggbb.</summary>
    public string? AccentColour { get; set; }
}
