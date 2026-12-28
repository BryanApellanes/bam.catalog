using Bam.Data;
using Bam.Data.Repositories;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;
using Bam.Protocol.Claims;
using System.Diagnostics;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The race backstop (bamtk#518, bam.catalog#1's security review): in a SQL store the host name's unique index refuses
/// a second entry even when the check before create is skipped, as when two runs race past it at once, including two
/// separate processes writing to one SQLite file.
/// </summary>
[UnitTestMenu("Host uniqueness Should", Selector = "hostunique")]
public class HostUniquenessShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RefuseASecondEntryForAHostInASqlStore()
    {
        When.A<HostUniquenessShould>("writes contoso.dev.whoiam.is twice straight to a SQLite store, past the store's own check", () => this, _ =>
        {
            string directory = Path.Combine(Path.GetTempPath(), "bam-onboarding-unique-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            ServiceRegistry registry = new ServiceRegistry()
                .For<IDaoCodeWriter>().Use<HandlebarsCSharpDaoCodeWriter>()
                .For<ISchemaProvider>().Use<SchemaProvider>()
                .For<IDaoGenerator>().Use<DaoGenerator>()
                .For<IWrapperGenerator>().Use<HandlebarsWrapperGenerator>();
            DaoRepository repository = new DaoRepository(registry.Get<ISchemaProvider>(), registry.Get<IDaoGenerator>(), registry.Get<IWrapperGenerator>(), new SQLiteDatabase(directory, "Hosts"), null);
            repository.WarningsAsErrors = false;
            repository.AddType(typeof(HostData));

            HostData first = repository.Create(new HostData { Host = "contoso.dev.whoiam.is", TenantId = "t-contoso", ApplicationHandle = "identity", Level = "dev", Verified = true });
            string second;
            try
            {
                HostData? raced = repository.Create(new HostData { Host = "contoso.dev.whoiam.is", TenantId = "t-mallory", ApplicationHandle = "identity", Level = "dev", Verified = true });
                second = raced is null ? "refused: " + (repository.LastException?.Message ?? "no reason") : "saved";
            }
            catch (Exception ex)
            {
                second = "refused: " + ex.Message;
            }
            List<string> owners = repository.Query<HostData>((Func<HostData, bool>)(host => host.Host == "contoso.dev.whoiam.is")).Select(host => host.TenantId).ToList();
            return new UniqueOutcome(first is not null, second, owners);
        })
        .TheTest
        .ShouldPass<UniqueOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first entry is saved", outcome.FirstSaved);
            because.ItsTrue($"the second is refused by the store ({outcome.Second})", outcome.Second.StartsWith("refused", StringComparison.Ordinal));
            because.ItsTrue($"and only contoso holds the name ({string.Join(",", outcome.Owners)})", outcome.Owners.SequenceEqual(new[] { "t-contoso" }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LetOnlyOneOfTwoRacingProcessesHoldAHost()
    {
        When.A<HostUniquenessShould>("starts two processes that each write contoso.dev.whoiam.is to one SQLite store at the same moment", () => this, _ =>
        {
            string root = Path.Combine(Path.GetTempPath(), "bam-onboarding-race-" + Guid.NewGuid().ToString("N"));
            string storeDirectory = Path.Combine(root, "store");
            string goFile = Path.Combine(root, "go");
            DaoRepository repository = OnboardingStores.Sqlite(storeDirectory, "Race");
            string contoso = TenantIds.New();
            string fabrikam = TenantIds.New();
            List<Process> writers = new List<Process>
            {
                HostRaceWriter.Start(storeDirectory, contoso, goFile, Path.Combine(root, "contoso")),
                HostRaceWriter.Start(storeDirectory, fabrikam, goFile, Path.Combine(root, "fabrikam")),
            };
            List<string> results = new List<string>();
            try
            {
                List<Task<string?>> ready = writers.Select(writer => Task.Run(() => HostRaceWriter.NextSaid(writer))).ToList();
                bool bothReady = Task.WaitAll(ready.ToArray(), TimeSpan.FromMinutes(5)) && ready.All(line => line.Result == "ready");
                File.WriteAllText(goFile, "go");
                foreach (Process writer in writers)
                {
                    Task<string?> said = Task.Run(() => HostRaceWriter.NextSaid(writer));
                    bool answered = said.Wait(TimeSpan.FromMinutes(3));
                    string output = answered ? said.Result ?? "said nothing" : "still running";
                    results.Add(bothReady ? output : "not ready: " + output);
                    writer.WaitForExit((int)TimeSpan.FromMinutes(1).TotalMilliseconds);
                }
            }
            finally
            {
                foreach (Process writer in writers.Where(writer => !writer.HasExited))
                {
                    writer.Kill();
                }
            }
            List<string> owners = repository.Query<HostData>(new Dictionary<string, object> { [nameof(HostData.Host)] = HostRaceWriter.Host }).Select(host => host.TenantId == contoso ? "contoso" : host.TenantId == fabrikam ? "fabrikam" : "other").ToList();
            return new RaceOutcome(results, owners, writers.Select(writer => writer.Id).Distinct().Count());
        })
        .TheTest
        .ShouldPass<RaceOutcome>((because, outcome) =>
        {
            because.ItsTrue($"two separate processes raced ({outcome.Processes})", outcome.Processes == 2 && outcome.Results.Count == 2);
            because.ItsTrue($"exactly one saved the host ({string.Join(" | ", outcome.Results)})", outcome.Results.Count(result => result == "saved") == 1);
            because.ItsTrue($"the other was refused by the store's unique index ({string.Join(" | ", outcome.Results)})", outcome.Results.Count(result => result.StartsWith("refused", StringComparison.Ordinal) && result.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)) == 1);
            because.ItsTrue($"and the store holds one entry for the name ({string.Join(",", outcome.Owners)})", outcome.Owners.Count == 1 && outcome.Owners[0] != "other");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record RaceOutcome(List<string> Results, List<string> Owners, int Processes);

    private sealed record UniqueOutcome(bool FirstSaved, string Second, List<string> Owners);
}
