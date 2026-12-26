using Bam.Data;
using Bam.Data.Repositories;
using Bam.Data.Schema;
using Bam.Data.SQLite;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The race backstop (bamtk#518, bam.catalog#1's security review): in a SQL store the host name's unique index refuses
/// a second entry even when the check before create is skipped, as when two runs race past it at once.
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

            HostData first = repository.Create(new HostData { Host = "contoso.dev.whoiam.is", OrganizationHandle = "contoso", ApplicationHandle = "identity", Level = "dev", Verified = true });
            string second;
            try
            {
                HostData? raced = repository.Create(new HostData { Host = "contoso.dev.whoiam.is", OrganizationHandle = "mallory", ApplicationHandle = "identity", Level = "dev", Verified = true });
                second = raced is null ? "refused: " + (repository.LastException?.Message ?? "no reason") : "saved";
            }
            catch (Exception ex)
            {
                second = "refused: " + ex.Message;
            }
            List<string> owners = repository.Query<HostData>((Func<HostData, bool>)(host => host.Host == "contoso.dev.whoiam.is")).Select(host => host.OrganizationHandle).ToList();
            return new UniqueOutcome(first is not null, second, owners);
        })
        .TheTest
        .ShouldPass<UniqueOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first entry is saved", outcome.FirstSaved);
            because.ItsTrue($"the second is refused by the store ({outcome.Second})", outcome.Second.StartsWith("refused", StringComparison.Ordinal));
            because.ItsTrue($"and only contoso holds the name ({string.Join(",", outcome.Owners)})", outcome.Owners.SequenceEqual(new[] { "contoso" }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record UniqueOutcome(bool FirstSaved, string Second, List<string> Owners);
}
