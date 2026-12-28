using Bam.Data.Repositories;
using Bam.DependencyInjection;
using Bam.Protocol.Profile;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding;

/// <summary>Registers onboarding with a <see cref="ServiceRegistry"/>. Only the identity service calls it.</summary>
public static class OnboardingServices
{
    /// <summary>
    /// Builds the onboarding run over the registry's catalog source, profile manager, name claims and repository: the
    /// organization step, the brand step, then the host step. Later stories add the membership, branding, invitation
    /// and subscription steps. A store that can't enforce unique indexes is refused here, so the service doesn't start.
    /// Live checks come from an <c>IReadOnlyList&lt;ILiveCheck&gt;</c>, when registered, and the level's sources from
    /// <see cref="OnboardingLiveSources"/>, which must be bound: a level with none binds
    /// <see cref="OnboardingLiveSources.None"/>, so missing settings are never read as "no sources".
    /// </summary>
    /// <param name="registry">A registry with <see cref="ICatalogSource"/>, <see cref="IProfileManager"/>,
    /// <see cref="IRepository"/>, the name claims, <see cref="ITenantOccupancy"/> and <see cref="OnboardingLiveSources"/> bound.</param>
    /// <returns>The registry, with <see cref="IOnboardingLedger"/>, <see cref="IHostStore"/>,
    /// <see cref="IHostDirectory"/>, <see cref="IListingAnswers"/>, <see cref="IDomainProofs"/> and
    /// <see cref="OnboardingRun"/> bound.</returns>
    /// <exception cref="InvalidOperationException">The store can't enforce unique indexes, or the name claims, the
    /// occupancy check or the live-source settings aren't bound.</exception>
    public static ServiceRegistry AddOnboarding(this ServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        IRepository repository = registry.Get<IRepository>();
        OnboardingStoreCheck.RequireUniqueIndexes(repository);
        // bam.protocol#356 replaces this: the identity service binds the real claim store once framework ships it.
        if (!registry.Contains<INameClaims>())
        {
            throw new InvalidOperationException("Onboarding won't start: no name claims are bound. It waits for the claim store (bam.protocol#356).");
        }
        INameClaims claims = registry.Get<INameClaims>();
        // Like the claim store: undo must be able to ask whether an organization holds people (bam.protocol).
        if (!registry.Contains<ITenantOccupancy>())
        {
            throw new InvalidOperationException("Onboarding won't start: nothing that reads whether an organization holds people (ITenantOccupancy) is bound, so undo couldn't refuse one that does.");
        }
        if (!registry.Contains<OnboardingLiveSources>())
        {
            throw new InvalidOperationException("Onboarding won't start: the level's live sources aren't bound. Bind OnboardingLiveSources, or OnboardingLiveSources.None for a level that has none.");
        }
        ITenantOccupancy occupancy = registry.Get<ITenantOccupancy>();
        foreach (Type type in OnboardingStoreCheck.StoredTypes)
        {
            repository.AddType(type);
        }
        RepositoryListingAnswers answers = new RepositoryListingAnswers(repository);
        RepositoryHostStore hosts = new RepositoryHostStore(repository, answers);
        RepositoryDomainProofs proofs = new RepositoryDomainProofs(repository);
        RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(repository);
        ICatalogSource catalog = registry.Get<ICatalogSource>();
        CatalogRules rules = new CatalogRules();
        IReadOnlyList<ILiveCheck> liveChecks = registry.Contains<IReadOnlyList<ILiveCheck>>() ? registry.Get<IReadOnlyList<ILiveCheck>>() : Array.Empty<ILiveCheck>();
        OnboardingLiveSources liveSources = registry.Get<OnboardingLiveSources>();
        OnboardingRun run = new OnboardingRun(
            new IOnboardingStep[]
            {
                new OrganizationStep(registry.Get<IProfileManager>(), catalog, rules, claims, answers, occupancy),
                new BrandStep(catalog, rules, claims, repository),
                new HostStep(catalog, hosts, new HostNames(), claims, answers, proofs),
            },
            ledger,
            liveChecks,
            liveSources);
        registry.For<IOnboardingLedger>().Use(ledger);
        registry.For<IHostStore>().Use(hosts);
        registry.For<IHostDirectory>().Use(hosts);
        registry.For<IListingAnswers>().Use(answers);
        registry.For<IDomainProofs>().Use(proofs);
        registry.For<OnboardingRun>().Use(run);
        return registry;
    }
}
