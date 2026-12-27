using Bam.Data.Objects;
using Bam.Data.Repositories;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Test;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// Where a run executes (threeheadz-tracker#94, revision 13): a store that can't enforce unique indexes is refused when
/// the service starts, and onboarding won't start without name claims.
/// </summary>
[UnitTestMenu("Onboarding stores Should", Selector = "onboardstores")]
public class OnboardingStoresShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RefuseAStoreWithoutUniqueIndexesAtStart()
    {
        ObjectDataRepository objects = OnboardingStores.Create(nameof(RefuseAStoreWithoutUniqueIndexesAtStart));

        When.A<OnboardingStoresShould>("starts onboarding over an object store, over SQLite without name claims, and over SQLite with them", () => this, _ =>
        {
            ServiceRegistry objectRegistry = Registry(objects, new ProfileManager(new EncryptedProfileRepository(objects)));
            objectRegistry.For<INameClaims>().Use(new MemoryNameClaims());
            string refused = OnboardingStores.Catch(() => objectRegistry.AddOnboarding());

            DaoRepository sqlite = Sqlite("start");
            string noClaims = OnboardingStores.Catch(() => Registry(sqlite, new MemoryOrganizations()).AddOnboarding());

            DaoRepository started = Sqlite("started");
            ServiceRegistry registry = Registry(started, new MemoryOrganizations());
            registry.For<INameClaims>().Use(new MemoryNameClaims());
            string accepted = OnboardingStores.Catch(() => registry.AddOnboarding());
            OnboardingRun? run = accepted == "no exception" ? registry.Get<OnboardingRun>() : null;
            OnboardingResult? applied = run?.Apply(OnboardingStores.Contoso, "owner");
            int hosts = started.RetrieveAll<HostData>().Count();
            return new StartOutcome(refused, noClaims, accepted, run?.StepNames.ToList() ?? new List<string>(), applied, hosts, OnboardingStoreCheck.EnforcesUniqueIndexes(objects), OnboardingStoreCheck.EnforcesUniqueIndexes(started));
        })
        .TheTest
        .ShouldPass<StartOutcome>((because, outcome) =>
        {
            because.ItsTrue($"an object store is refused at start ({outcome.Refused})", outcome.Refused == "InvalidOperationException: Onboarding won't start: its store must enforce unique indexes (a Bam.Data DaoRepository over a SQL database such as SQLite), and ObjectDataRepository can't.");
            because.ItsTrue($"without name claims it won't start either ({outcome.NoClaims})", outcome.NoClaims == "InvalidOperationException: Onboarding won't start: no name claims are bound. It waits for the claim store (bam.protocol#356).");
            because.ItsTrue($"SQLite is accepted ({outcome.Accepted})", outcome.Accepted == "no exception" && outcome.Steps.SequenceEqual(new[] { "organization", "brands", "hosts" }));
            because.ItsTrue($"and the run works over it ({outcome.Applied?.Failure ?? "finished"}, {outcome.Hosts} host)", outcome.Applied is not null && outcome.Applied.Finished && outcome.Hosts == 1);
            because.ItsTrue("the check tells the two apart", !outcome.ObjectsEnforce && outcome.SqliteEnforces);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static ServiceRegistry Registry(IRepository repository, IProfileManager profiles)
    {
        ServiceRegistry registry = new ServiceRegistry();
        registry.For<IRepository>().Use(repository);
        registry.For<ICatalogSource>().Use(new FixedCatalogSource());
        registry.For<IProfileManager>().Use(profiles);
        return registry;
    }

    private static DaoRepository Sqlite(string name)
    {
        string directory = Path.Combine(Path.GetTempPath(), "bam-onboarding-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        ServiceRegistry generators = new ServiceRegistry()
            .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
            .For<ISchemaProvider>().Use<SchemaProvider>()
            .For<IDaoGenerator>().Use<DaoGenerator>()
            .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
        DaoRepository repository = new DaoRepository(generators.Get<ISchemaProvider>(), generators.Get<IDaoGenerator>(), generators.Get<IWrapperGenerator>(), new SQLiteDatabase(directory, "Onboarding"), null);
        repository.WarningsAsErrors = false;
        return repository;
    }

    private sealed record StartOutcome(string Refused, string NoClaims, string Accepted, List<string> Steps, OnboardingResult? Applied, int Hosts, bool ObjectsEnforce, bool SqliteEnforces);
}
