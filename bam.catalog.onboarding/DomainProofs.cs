using System.Security.Cryptography;
using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// A pending proof that an organization owns a domain (threeheadz-tracker#94, revision 13, A customer's own domain).
/// It's unique on organization and host, so several organizations may have one for the same host and a mistaken or
/// hostile entry never blocks the real owner. A host row is made only when the proof succeeds (bam.sites#345).
/// </summary>
public class DomainProofData : KeyedAuditRepoData
{
    /// <summary>The organization's tenant id.</summary>
    [CompositeKey]
    public string TenantId { get; set; } = string.Empty;

    /// <summary>The host, lower case.</summary>
    [CompositeKey]
    public string Host { get; set; } = string.Empty;

    /// <summary>The application the host is to reach.</summary>
    public string ApplicationHandle { get; set; } = string.Empty;

    /// <summary>The level: dev, test or prod. Proofs are per level.</summary>
    public string Level { get; set; } = string.Empty;

    /// <summary>The random value the TXT record <c>_bam-verify.&lt;host&gt;</c> must hold.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>When it was issued, in UTC.</summary>
    public DateTime IssuedUtc { get; set; }

    /// <summary>A new random proof value.</summary>
    /// <returns>64 hex digits.</returns>
    public static string NewValue() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
}

/// <summary>Keeps pending domain proofs.</summary>
public interface IDomainProofs
{
    /// <summary>One organization's pending proof for a host, or null.</summary>
    DomainProofData? Find(string tenantId, string host);

    /// <summary>Every organization's pending proof for a host.</summary>
    IReadOnlyList<DomainProofData> ForHost(string host);

    /// <summary>Adds a pending proof; refused when the organization already has one for the host.</summary>
    DomainProofData Add(DomainProofData proof);

    /// <summary>Removes one organization's pending proof for a host. Throws when the store refuses; false when there was none.</summary>
    bool Remove(string tenantId, string host);
}

/// <summary>Keeps pending domain proofs in a Bam.Data repository.</summary>
public sealed class RepositoryDomainProofs : IDomainProofs
{
    private readonly IRepository _repository;

    /// <summary>Keeps proofs in the given repository.</summary>
    /// <param name="repository">The repository.</param>
    public RepositoryDomainProofs(IRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    /// <inheritdoc />
    public DomainProofData? Find(string tenantId, string host)
    {
        string normal = RepositoryHostStore.Normalize(host);
        return Rows(normal).FirstOrDefault(row => row.TenantId == tenantId);
    }

    /// <inheritdoc />
    public IReadOnlyList<DomainProofData> ForHost(string host) => Rows(RepositoryHostStore.Normalize(host)).ToList();

    /// <inheritdoc />
    public DomainProofData Add(DomainProofData proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        proof.Host = RepositoryHostStore.Normalize(proof.Host);
        if (Find(proof.TenantId, proof.Host) is not null)
        {
            throw new InvalidOperationException($"A proof for {proof.Host} is already pending for this organization.");
        }
        DomainProofData? saved = _repository.Create(proof);
        if (saved is null)
        {
            throw new InvalidOperationException($"The store refused the proof for {proof.Host}: {_repository.LastException?.Message ?? "no reason given"}");
        }
        return saved;
    }

    /// <inheritdoc />
    public bool Remove(string tenantId, string host)
    {
        bool removed = false;
        foreach (DomainProofData row in Rows(RepositoryHostStore.Normalize(host)).Where(row => row.TenantId == tenantId).ToList())
        {
            if (!_repository.Delete(row))
            {
                throw new InvalidOperationException($"The store refused to remove the proof for {row.Host}: {_repository.LastException?.Message ?? "no reason given"}");
            }
            removed = true;
        }
        return removed;
    }

    private IEnumerable<DomainProofData> Rows(string host) =>
        _repository.Query<DomainProofData>((Func<DomainProofData, bool>)(row => row.Host == host));
}
