using Bam.Catalog;
using Bam.Test;

namespace Bam.Catalog.Tests.Unit;

/// <summary>
/// How each application addresses its customers (threeheadz-tracker#94, revision 13, Customer addresses):
/// <c>customerAddresses</c> on the application, <c>customerHosts</c> on the one domain a named-host application uses.
/// </summary>
[UnitTestMenu("Customer addresses Should", Selector = "customeraddresses")]
public class CustomerAddressesShould : UnitTestMenuContainer
{
    [UnitTest]
    public void ReadTheValueFromTheCatalogFile()
    {
        When.A<CustomerAddressesShould>("loads the sample catalog and reads each application's customerAddresses (bamtk#518)", () => this, _ =>
        {
            CatalogDocument document = new FileCatalogSource(Path.Combine(AppContext.BaseDirectory, "TestData", FileCatalogSource.FileName), new CatalogRules()).Load();
            return new ReadOutcome(
                CustomerAddressKinds.Of(document.Application("identity")!),
                CustomerAddressKinds.Of(document.Application("logger")!),
                document.Application("agent")!.CustomerAddresses,
                CustomerAddressKinds.Of(document.Application("agent")!),
                document.Domain("whoiam.is")!.CustomerHosts,
                document.Domain("lumberjack.live")!.CustomerHosts);
        })
        .TheTest
        .ShouldPass<ReadOutcome>((because, outcome) =>
        {
            because.ItsTrue($"identity is named-host and logger product-host, as written ({outcome.Identity}, {outcome.Logger})", outcome.Identity == CustomerAddressKinds.NamedHost && outcome.Logger == CustomerAddressKinds.ProductHost);
            because.ItsTrue($"left out, it reads as product-host, the one that puts no name in a host ({outcome.AgentWritten ?? "null"} -> {outcome.AgentRead})", outcome.AgentWritten is null && outcome.AgentRead == CustomerAddressKinds.ProductHost);
            because.ItsTrue("whoiam.is takes identity's customer hosts and lumberjack.live doesn't", outcome.WhoiamHosts && !outcome.LumberjackHosts);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void PassEachValueUsedAsTheDesignSays()
    {
        When.A<CustomerAddressesShould>("checks a catalog with one application of each kind", () => this, _ => new CatalogRules().Check(Sound()).Select(finding => finding.ToString()).ToList())
        .TheTest
        .ShouldPass<List<string>>((because, findings) =>
        {
            because.ItsTrue($"there are no findings ({string.Join(" | ", findings)})", findings.Count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindAnUnknownValue()
    {
        When.A<CustomerAddressesShould>("checks an application whose customerAddresses is misspelt", () => this, _ =>
        {
            CatalogDocument document = Sound();
            document.Applications.Add(new ApplicationEntry { Handle = "agent", Name = "Agent", CustomerAddresses = "named_host" });
            return new CatalogRules().Check(document).Select(finding => $"{finding.Kind} {finding}").ToList();
        })
        .TheTest
        .ShouldPass<List<string>>((because, findings) =>
        {
            because.ItsTrue($"the value is refused ({string.Join(" | ", findings)})", findings.SequenceEqual(new[] { "Invalid application agent: Its customerAddresses 'named_host' is not one of named-host, application, product-host." }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindANamedHostApplicationWithoutItsDomain()
    {
        When.A<CustomerAddressesShould>("checks a named-host application with no customer-host domain, and one whose only one is parked", () => this, _ =>
        {
            CatalogDocument none = Sound();
            none.Applications.Add(new ApplicationEntry { Handle = "device-registry", Name = "Device registry", CustomerAddresses = CustomerAddressKinds.NamedHost });
            CatalogDocument parked = Sound();
            parked.Applications.Add(new ApplicationEntry { Handle = "device-registry", Name = "Device registry", CustomerAddresses = CustomerAddressKinds.NamedHost });
            parked.Domains.Add(new DomainEntry { Name = "whatit.is", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = DomainStatuses.Parked, Application = "device-registry", CustomerHosts = true });
            CatalogRules rules = new CatalogRules();
            return new NamedHostOutcome(rules.Check(none).Select(finding => $"{finding.Kind} {finding}").ToList(), rules.Check(parked).Select(finding => $"{finding.Kind} {finding}").ToList());
        })
        .TheTest
        .ShouldPass<NamedHostOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a named-host application needs a domain that takes its customer hosts ({string.Join(" | ", outcome.None)})", outcome.None.SequenceEqual(new[] { "Missing application device-registry: Its customers get named hosts, but no domain takes customer hosts for it; mark exactly one live domain of device-registry customerHosts." }));
            because.ItsTrue($"and that domain must be live ({string.Join(" | ", outcome.Parked)})", outcome.Parked.SequenceEqual(new[] { "Invalid domain whatit.is: It takes customer hosts but is parked, not live." }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindACustomerHostDomainOnAnotherKindOfApplication()
    {
        When.A<CustomerAddressesShould>("marks customerHosts on a product-host, an application and an unset application's domain", () => this, _ =>
        {
            CatalogDocument document = Sound();
            document.Domains.Add(new DomainEntry { Name = "lumberjack.live", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Application = "logger", CustomerHosts = true });
            document.Domains.Add(new DomainEntry { Name = "sites.example", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Application = "digital-operations", CustomerHosts = true });
            document.Applications.Add(new ApplicationEntry { Handle = "agent", Name = "Agent" });
            document.Domains.Add(new DomainEntry { Name = "bambot.ai", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Application = "agent", CustomerHosts = true });
            return new CatalogRules().Check(document).Select(finding => $"{finding.Kind} {finding}").ToList();
        })
        .TheTest
        .ShouldPass<List<string>>((because, findings) =>
        {
            because.ItsTrue($"each is refused, naming the application's value ({string.Join(" | ", findings)})", findings.SequenceEqual(new[]
            {
                "Invalid domain lumberjack.live: It takes customer hosts, but logger's customerAddresses is product-host, not named-host.",
                "Invalid domain sites.example: It takes customer hosts, but digital-operations's customerAddresses is application, not named-host.",
                "Invalid domain bambot.ai: It takes customer hosts, but agent's customerAddresses is product-host, not named-host.",
            }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindTwoCustomerHostDomainsForOneApplication()
    {
        When.A<CustomerAddressesShould>("marks a second domain customerHosts for identity", () => this, _ =>
        {
            CatalogDocument document = Sound();
            document.Domains.Add(new DomainEntry { Name = "whoami.example", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Application = "identity", CustomerHosts = true });
            return new CatalogRules().Check(document).Select(finding => $"{finding.Kind} {finding}").ToList();
        })
        .TheTest
        .ShouldPass<List<string>>((because, findings) =>
        {
            because.ItsTrue($"only one domain may ({string.Join(" | ", findings)})", findings.SequenceEqual(new[] { "Duplicate domain whoami.example: It takes customer hosts for identity, and so does whoiam.is; only one domain may." }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void WarnWithoutRefusingWhenTheValueIsLeftOut()
    {
        When.A<CustomerAddressesShould>("checks a catalog where one application leaves customerAddresses out", () => this, _ =>
        {
            CatalogDocument document = Sound();
            document.Applications.Add(new ApplicationEntry { Handle = "agent", Name = "Agent" });
            CatalogRules rules = new CatalogRules();
            return new WarningOutcome(
                rules.Check(document).Select(finding => finding.ToString()).ToList(),
                rules.Warnings(document).Select(finding => $"{finding.Kind} {finding}").ToList(),
                rules.Warnings(Sound()).Count);
        })
        .TheTest
        .ShouldPass<WarningOutcome>((because, outcome) =>
        {
            because.ItsTrue($"leaving it out is no problem ({string.Join(" | ", outcome.Problems)})", outcome.Problems.Count == 0);
            because.ItsTrue($"but it is a warning that names the default ({string.Join(" | ", outcome.Warnings)})", outcome.Warnings.SequenceEqual(new[] { "Defaulted application agent: It has no customerAddresses, so it's read as product-host: its customers get no host of their own. Set it to say which." }));
            because.ItsTrue($"and a catalog that sets every value has no warnings ({outcome.SoundWarnings})", outcome.SoundWarnings == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static CatalogDocument Sound() => new CatalogDocument
    {
        Applications = new List<ApplicationEntry>
        {
            new ApplicationEntry { Handle = "identity", Name = "Identity", CustomerAddresses = CustomerAddressKinds.NamedHost },
            new ApplicationEntry { Handle = "digital-operations", Name = "Digital Operations", CustomerAddresses = CustomerAddressKinds.Application },
            new ApplicationEntry { Handle = "logger", Name = "Logger", CustomerAddresses = CustomerAddressKinds.ProductHost },
        },
        Products = new List<ProductEntry>
        {
            new ProductEntry { Handle = "whoiam", Name = "WhoIAm", Applications = new List<string> { "identity" } },
            new ProductEntry { Handle = "lumberjack", Name = "Lumberjack", Applications = new List<string> { "logger" } },
            new ProductEntry { Handle = "digital-operations-platform", Name = "Platform", Applications = new List<string> { "digital-operations" } },
        },
        Domains = new List<DomainEntry>
        {
            new DomainEntry { Name = "whoiam.is", Roles = new List<string> { DomainRoles.Application, DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Product = "whoiam", Application = "identity", CustomerHosts = true },
            new DomainEntry { Name = "threeheadz.com", Roles = new List<string> { DomainRoles.Organization, DomainRoles.Product }, MainRole = DomainRoles.Organization, Status = DomainStatuses.Live, Application = "digital-operations" },
        },
    };

    private sealed record ReadOutcome(string Identity, string Logger, string? AgentWritten, string AgentRead, bool WhoiamHosts, bool LumberjackHosts);

    private sealed record NamedHostOutcome(List<string> None, List<string> Parked);

    private sealed record WarningOutcome(List<string> Problems, List<string> Warnings, int SoundWarnings);
}
