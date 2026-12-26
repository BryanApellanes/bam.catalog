using Bam.Data;
using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>How a customer's host name is shaped.</summary>
public enum HostKind
{
    /// <summary>On one of our product domains, such as contoso.whoiam.is. Counts as soon as it's saved.</summary>
    Organization,

    /// <summary>One of the organization's brands under one of our domains: seattlesbest.whoiam.is.</summary>
    Brand,

    /// <summary>On a domain the customer owns, such as id.contoso.com. Counts only once a DNS record verifies it.</summary>
    CustomerDomain,
}

/// <summary>
/// One customer host name: it ties one organization, one application and one branding together. The host name has a
/// unique index, so two organizations or brands can never hold the same one, even when two runs race. A host name is
/// never proof of anything: who may enter comes from the token's tenant and membership (threeheadz-tracker#82).
/// </summary>
public class HostData : KeyedAuditRepoData
{
    /// <summary>The host name, lower case.</summary>
    [CompositeKey]
    [Index(Unique = true)]
    public string Host { get; set; } = string.Empty;

    /// <summary>The organization it belongs to.</summary>
    public string OrganizationHandle { get; set; } = string.Empty;

    /// <summary>The application it serves.</summary>
    public string ApplicationHandle { get; set; } = string.Empty;

    /// <summary>The brand whose branding it shows; null for the organization's default brand.</summary>
    public string? BrandHandle { get; set; }

    /// <summary>The level: dev, test or prod.</summary>
    public string Level { get; set; } = string.Empty;

    /// <summary>The host's <see cref="HostKind"/>, by name.</summary>
    public string Kind { get; set; } = nameof(HostKind.Organization);

    /// <summary>
    /// True once the host counts. Hosts on our own domains are verified when saved; one on a customer's domain stays
    /// false until its DNS record is checked.
    /// </summary>
    public bool Verified { get; set; }
}
