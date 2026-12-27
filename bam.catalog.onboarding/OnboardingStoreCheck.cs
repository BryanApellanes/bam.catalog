using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Refuses, at start, a store that can't enforce unique indexes (threeheadz-tracker#94, revision 13, Where a run
/// executes). Hosts, claims and the ledger rely on them, so two runs racing for one name can't both win. A Bam.Data
/// <see cref="DaoRepository"/> over a SQL database (SQLite in the identity service) enforces them; the object and file
/// stores don't.
/// </summary>
public static class OnboardingStoreCheck
{
    /// <summary>The types onboarding keeps in its store.</summary>
    public static IReadOnlyList<Type> StoredTypes { get; } = new[]
    {
        typeof(HostData), typeof(OnboardingStepData), typeof(OnboardingOrderData), typeof(ListingAnswerData), typeof(DomainProofData), typeof(BrandData),
    };

    /// <summary>Whether <paramref name="repository"/> enforces unique indexes.</summary>
    /// <param name="repository">The store.</param>
    /// <returns>True for a <see cref="DaoRepository"/>, whose SQL database enforces them.</returns>
    public static bool EnforcesUniqueIndexes(IRepository repository) => repository is DaoRepository;

    /// <summary>Throws when <paramref name="repository"/> can't enforce unique indexes, so onboarding doesn't start.</summary>
    /// <param name="repository">The store.</param>
    /// <exception cref="InvalidOperationException">It can't.</exception>
    public static void RequireUniqueIndexes(IRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (!EnforcesUniqueIndexes(repository))
        {
            throw new InvalidOperationException($"Onboarding won't start: its store must enforce unique indexes (a Bam.Data DaoRepository over a SQL database such as SQLite), and {repository.GetType().Name} can't.");
        }
    }
}
