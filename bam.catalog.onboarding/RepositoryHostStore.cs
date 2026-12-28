using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Keeps customer host entries in a Bam.Data repository. In a SQL store, <see cref="HostData.Host"/>'s unique index
/// refuses a second entry for a name, so two runs racing for it can't both win. As an <see cref="IHostDirectory"/> it
/// answers only verified hosts whose organization's stored listing answer is listed (a missing answer means unlisted).
/// </summary>
public sealed class RepositoryHostStore : IHostStore, IHostDirectory
{
    private readonly IRepository _repository;
    private readonly IListingAnswers _answers;

    /// <summary>Keeps hosts in the given repository, reading listing answers from the same one.</summary>
    /// <param name="repository">The repository.</param>
    public RepositoryHostStore(IRepository repository) : this(repository, new RepositoryListingAnswers(repository))
    {
    }

    /// <summary>Keeps hosts in the given repository.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="answers">The listing answers the directory reads.</param>
    public RepositoryHostStore(IRepository repository, IListingAnswers answers)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _answers = answers ?? throw new ArgumentNullException(nameof(answers));
    }

    /// <summary>Lower-cases a host name and drops a trailing dot, so Contoso.WhoIAm.is. and contoso.whoiam.is match.</summary>
    /// <param name="host">The host name.</param>
    /// <returns>The normal form.</returns>
    public static string Normalize(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        return host.Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <inheritdoc />
    HostData? IHostStore.Find(string host) => FindAny(host);

    /// <inheritdoc />
    HostData? IHostDirectory.Find(string host)
    {
        HostData? found = FindAny(host);
        return found is not null && found.Verified && _answers.Read(found.TenantId) == OnboardingListing.Listed ? found : null;
    }

    /// <inheritdoc />
    public HostData Add(HostData host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Host = Normalize(host.Host);
        if (FindAny(host.Host) is not null)
        {
            throw new InvalidOperationException($"{host.Host} is already held.");
        }
        HostData? saved;
        try
        {
            saved = _repository.Create(host);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"The store refused {host.Host}: {ex.Message}", ex);
        }
        if (saved is null)
        {
            throw new InvalidOperationException($"The store refused {host.Host}: {_repository.LastException?.Message ?? "no reason given"}");
        }
        return saved;
    }

    /// <inheritdoc />
    public bool Remove(string host)
    {
        bool removed = false;
        foreach (HostData row in Rows(Normalize(host)).ToList())
        {
            if (!_repository.Delete(row))
            {
                throw new InvalidOperationException($"The store refused to remove {row.Host}.");
            }
            removed = true;
        }
        return removed;
    }

    private HostData? FindAny(string host) => Rows(Normalize(host)).FirstOrDefault();

    // One equality query on the indexed Host column, not every row: the directory answers on each site request.
    private IEnumerable<HostData> Rows(string host) =>
        _repository.Query<HostData>(new Dictionary<string, object> { [nameof(HostData.Host)] = host });
}
