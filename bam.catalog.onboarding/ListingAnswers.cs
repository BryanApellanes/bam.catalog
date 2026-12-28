using Bam.Data;
using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// A customer's stored listing answer, one per organization (threeheadz-tracker#94, revision 13, Listed and unlisted
/// customers). Every path that adds a host or a customer domain reads it. It holds a reference to where the customer
/// agreed, never the agreement's text.
/// </summary>
public class ListingAnswerData : KeyedAuditRepoData
{
    /// <summary>The organization's opaque tenant id.</summary>
    [CompositeKey]
    [Index(Unique = true)]
    public string TenantId { get; set; } = string.Empty;

    /// <summary>The answer: an <see cref="OnboardingListing"/>, by name.</summary>
    public string Answer { get; set; } = string.Empty;

    /// <summary>When it was recorded, in UTC.</summary>
    public DateTime RecordedUtc { get; set; }

    /// <summary>Who recorded it: the owner's account id.</summary>
    public string RecordedBy { get; set; } = string.Empty;

    /// <summary>Where the customer agreed or answered: an email's date, a form's id.</summary>
    public string? Reference { get; set; }
}

/// <summary>Reads and records customers' listing answers.</summary>
public interface IListingAnswers
{
    /// <summary>The stored answer for a tenant, or null.</summary>
    /// <param name="tenantId">The tenant id.</param>
    /// <returns>The answer.</returns>
    ListingAnswerData? Find(string tenantId);

    /// <summary>The answer that counts: a missing answer means unlisted.</summary>
    /// <param name="tenantId">The tenant id.</param>
    /// <returns>The answer.</returns>
    OnboardingListing Read(string tenantId);

    /// <summary>Records an answer, replacing the tenant's earlier one. Throws when the store refuses it.</summary>
    /// <param name="answer">The answer.</param>
    void Record(ListingAnswerData answer);

    /// <summary>Removes a tenant's answer. Throws when the store refuses.</summary>
    /// <param name="tenantId">The tenant id.</param>
    /// <returns>Whether one was removed: false when there was none.</returns>
    bool Remove(string tenantId);
}

/// <summary>Keeps listing answers in a Bam.Data repository.</summary>
public sealed class RepositoryListingAnswers : IListingAnswers
{
    private readonly IRepository _repository;

    /// <summary>Keeps answers in the given repository.</summary>
    /// <param name="repository">The repository.</param>
    public RepositoryListingAnswers(IRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    /// <inheritdoc />
    public ListingAnswerData? Find(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return Rows(tenantId).FirstOrDefault();
    }

    /// <inheritdoc />
    public OnboardingListing Read(string tenantId)
    {
        ListingAnswerData? found = string.IsNullOrWhiteSpace(tenantId) ? null : Find(tenantId);
        return found is not null && Enum.TryParse(found.Answer, out OnboardingListing answer) && answer == OnboardingListing.Listed
            ? OnboardingListing.Listed
            : OnboardingListing.Unlisted;
    }

    /// <inheritdoc />
    public void Record(ListingAnswerData answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer.TenantId);
        ListingAnswerData? existing = Find(answer.TenantId);
        if (existing is null)
        {
            if (_repository.Create(answer) is null)
            {
                throw new InvalidOperationException($"The store refused the listing answer: {_repository.LastException?.Message ?? "no reason given"}");
            }
            return;
        }
        existing.Answer = answer.Answer;
        existing.RecordedUtc = answer.RecordedUtc;
        existing.RecordedBy = answer.RecordedBy;
        existing.Reference = answer.Reference;
        if (_repository.Update(existing) is null)
        {
            throw new InvalidOperationException($"The store refused the changed listing answer ({answer.Answer}); the stored answer is still {Find(answer.TenantId)?.Answer ?? "missing"}: {_repository.LastException?.Message ?? "no reason given"}");
        }
    }

    /// <inheritdoc />
    public bool Remove(string tenantId)
    {
        bool removed = false;
        foreach (ListingAnswerData row in Rows(tenantId).ToList())
        {
            if (!_repository.Delete(row))
            {
                throw new InvalidOperationException($"The store refused to remove the listing answer: {_repository.LastException?.Message ?? "no reason given"}");
            }
            removed = true;
        }
        return removed;
    }

    private IEnumerable<ListingAnswerData> Rows(string tenantId) =>
        _repository.Query<ListingAnswerData>((Func<ListingAnswerData, bool>)(row => row.TenantId == tenantId));
}
