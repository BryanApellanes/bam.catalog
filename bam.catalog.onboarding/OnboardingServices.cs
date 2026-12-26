using Bam.Data.Repositories;
using Bam.DependencyInjection;
using Bam.Protocol.Profile;

namespace Bam.Catalog.Onboarding;

/// <summary>Registers onboarding with a <see cref="ServiceRegistry"/>.</summary>
public static class OnboardingServices
{
    /// <summary>
    /// Builds the onboarding run from the registry's catalog source, profile manager and a repository for the ledger
    /// and the host entries: the organization step, then the host step. Later stories add the membership, branding,
    /// subscription and invitation steps between and after them.
    /// </summary>
    /// <param name="registry">A registry with <see cref="ICatalogSource"/>, <see cref="IProfileManager"/> and
    /// <see cref="IRepository"/> bound.</param>
    /// <returns>The registry, with <see cref="IOnboardingLedger"/>, <see cref="IHostStore"/>,
    /// <see cref="IHostDirectory"/> and <see cref="OnboardingRun"/> bound.</returns>
    public static ServiceRegistry AddOnboarding(this ServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        IRepository repository = registry.Get<IRepository>();
        RepositoryHostStore hosts = new RepositoryHostStore(repository);
        RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(repository);
        ICatalogSource catalog = registry.Get<ICatalogSource>();
        CatalogRules rules = new CatalogRules();
        OnboardingRun run = new OnboardingRun(
            new IOnboardingStep[]
            {
                new OrganizationStep(registry.Get<IProfileManager>(), catalog, rules),
                new HostStep(catalog, hosts, new HostNames()),
            },
            ledger);
        registry.For<IOnboardingLedger>().Use(ledger);
        registry.For<IHostStore>().Use(hosts);
        registry.For<IHostDirectory>().Use(hosts);
        registry.For<OnboardingRun>().Use(run);
        return registry;
    }
}
