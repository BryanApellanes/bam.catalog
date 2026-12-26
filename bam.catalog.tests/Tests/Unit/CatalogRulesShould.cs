using Bam.Catalog;
using Bam.Test;

namespace Bam.Catalog.Tests.Unit;

[UnitTestMenu("CatalogRules Should", Selector = "catalogrules")]
public class CatalogRulesShould : UnitTestMenuContainer
{
    [UnitTest]
    public void PassASoundCatalog()
    {
        When.A<CatalogRulesShould>("checks a sound catalog and the reserved names it adds (bamtk#515)", () => this, _ =>
        {
            CatalogDocument document = Sound();
            CatalogRules rules = new CatalogRules();
            IReadOnlySet<string> reserved = rules.ReservedNames(document);
            return new SoundOutcome(rules.Check(document).Select(finding => finding.ToString()).ToList(), reserved.Contains("www") && reserved.Contains("id"), reserved.Contains("logger"), reserved.Contains("retail"), reserved.Contains("starbucks"),
                document.Product("lumberjack")?.Name, document.Domain("whoiam.is")?.MainRole, document.Sku("nope"));
        })
        .TheTest
        .ShouldPass<SoundOutcome>((because, outcome) =>
        {
            because.ItsTrue($"there are no findings ({string.Join("; ", outcome.Findings)})", outcome.Findings.Count == 0);
            because.ItsTrue("our own names are reserved, including those only organizations can't take (id)", outcome.ReservesWww);
            because.ItsTrue("so is every application handle", outcome.ReservesApplication);
            because.ItsTrue("and every domain's page", outcome.ReservesPage);
            because.ItsTrue("but not a customer's name", !outcome.ReservesCustomer);
            because.ItsTrue($"entries are found by handle ({outcome.ProductName}, {outcome.MainRole})", outcome.ProductName == "Lumberjack" && outcome.MainRole == "product" && outcome.Missing is null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindBrokenLinksDuplicatesAndReservedNames()
    {
        When.A<CatalogRulesShould>("checks catalogs with a missing product, a duplicate handle, a bundle with an unknown SKU, and applications taking reserved names", () => this, _ =>
        {
            CatalogRules rules = new CatalogRules();
            CatalogDocument missingProduct = Sound();
            missingProduct.Skus.Add(new SkuEntry { Handle = "ghost-sku", Name = "Ghost", Product = "ghost", Quantity = 1, Unit = "seat", Interval = SkuIntervals.Month });
            CatalogDocument duplicate = Sound();
            duplicate.Products.Add(new ProductEntry { Handle = "lumberjack", Name = "Lumberjack again", Applications = new List<string> { "logger" } });
            CatalogDocument unknownSku = Sound();
            unknownSku.Bundles.Add(new BundleEntry { Handle = "growth", Name = "Growth", Skus = new List<string> { "lumberjack-1gb", "nope", "lumberjack-1gb" } });
            CatalogDocument reserved = Sound();
            reserved.Applications.Add(new ApplicationEntry { Handle = "www", Name = "Web" });
            reserved.Applications.Add(new ApplicationEntry { Handle = "retail", Name = "Retail" });
            CatalogDocument unknownApplication = Sound();
            unknownApplication.Products.Add(new ProductEntry { Handle = "empty", Name = "Empty" });
            unknownApplication.Products.Add(new ProductEntry { Handle = "phantom", Name = "Phantom", Applications = new List<string> { "phantom-app" } });
            unknownApplication.Domains.Add(new DomainEntry { Name = "phantom.io", Roles = new List<string> { DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Parked, Product = "phantom-x", Application = "phantom-app" });
            return new BrokenOutcome(Describe(rules.Check(missingProduct)), Describe(rules.Check(duplicate)), Describe(rules.Check(unknownSku)), Describe(rules.Check(reserved)), Describe(rules.Check(unknownApplication)));
        })
        .TheTest
        .ShouldPass<BrokenOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a SKU naming a missing product is found ({Join(outcome.MissingProduct)})", outcome.MissingProduct.SequenceEqual(new[] { "UnknownReference sku ghost-sku: It names product 'ghost', which the catalog doesn't define." }));
            because.ItsTrue($"a duplicate handle is found ({Join(outcome.Duplicate)})", outcome.Duplicate.SequenceEqual(new[] { "Duplicate product lumberjack: Another product already has the handle 'lumberjack'." }));
            because.ItsTrue($"a bundle's unknown and repeated SKUs are found ({Join(outcome.UnknownSku)})", outcome.UnknownSku.SequenceEqual(new[] { "Duplicate bundle growth: It lists SKU 'lumberjack-1gb' more than once.", "UnknownReference bundle growth: It names SKU 'nope', which the catalog doesn't define." }));
            because.ItsTrue($"applications on our own names and on a domain's page are found ({Join(outcome.Reserved)})", outcome.Reserved.SequenceEqual(new[] { "Reserved application www: 'www' is one of our own names.", "Reserved application retail: 'retail' is already a domain's page." }));
            because.ItsTrue($"a product with no application, unknown applications and a domain's unknown links are found ({Join(outcome.UnknownApplication)})", outcome.UnknownApplication.SequenceEqual(new[]
            {
                "Missing product empty: It runs on no application.",
                "UnknownReference product phantom: It names application 'phantom-app', which the catalog doesn't define.",
                "UnknownReference domain phantom.io: It names product 'phantom-x', which the catalog doesn't define.",
                "UnknownReference domain phantom.io: It names application 'phantom-app', which the catalog doesn't define.",
            }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CheckEachValueIsInItsAllowedForm()
    {
        When.A<CatalogRulesShould>("checks entries with bad handles, missing names, bad SKU values and bad domain values", () => this, _ =>
        {
            CatalogRules rules = new CatalogRules();
            CatalogDocument document = Sound();
            document.Applications.Add(new ApplicationEntry { Handle = "Bad_Handle", Name = "Bad" });
            document.Applications.Add(new ApplicationEntry { Handle = "", Name = "No handle" });
            document.Applications.Add(new ApplicationEntry { Handle = "nameless", Name = " " });
            document.Applications.Add(null!);
            document.Skus.Add(new SkuEntry { Handle = "odd", Name = "Odd", Product = "lumberjack", Quantity = 0, Unit = "", Interval = "weekly" });
            document.Bundles.Add(new BundleEntry { Handle = "hollow", Name = "Hollow", Skus = null! });
            document.Domains.Add(new DomainEntry { Name = "Bad.Domain", Roles = new List<string> { "tenant" }, MainRole = "brand", Status = "gone", Pages = new List<string> { "ok", "Not_OK", "ok" } });
            document.Domains.Add(new DomainEntry { Name = "whoiam.is", Roles = new List<string>(), MainRole = "", Status = DomainStatuses.Live });
            document.Domains.Add(new DomainEntry { Name = "example.org", Roles = new List<string> { DomainRoles.Unused, null! }, MainRole = DomainRoles.Unused, Status = DomainStatuses.Reserved, Organization = " ", Brand = "", Pages = null! });
            document.Products.Add(new ProductEntry { Handle = "nulls", Name = "Nulls", Applications = new List<string> { "logger", null! } });
            return new FormsOutcome(Describe(rules.Check(document)));
        })
        .TheTest
        .ShouldPass<FormsOutcome>((because, outcome) =>
        {
            string[] expected =
            {
                "Invalid application Bad_Handle: 'Bad_Handle' is not a host label (lower-case letters, digits and hyphens, 1 to 63 characters).",
                "Missing application (no handle): It has no handle.",
                "Missing application nameless: It has no name.",
                "Invalid sku odd: Its quantity is 0; it must be more than zero.",
                "Missing sku odd: It has no unit.",
                "Invalid sku odd: Its interval 'weekly' is not one of once, month, year.",
                "Missing application #6: It is null.",
                "Missing bundle hollow: Its skus list is null; leave it out or use [].",
                "Missing bundle hollow: It holds no SKU.",
                "Invalid domain Bad.Domain: 'Bad.Domain' is not a lower-case domain name.",
                "Invalid domain Bad.Domain: Role 'tenant' is not one of organization, brand, application, product, feature, store, showcase, unused.",
                "Invalid domain Bad.Domain: Its main role 'brand' is not one of its roles.",
                "Invalid domain Bad.Domain: Its status 'gone' is not one of live, parked, reserved, unused.",
                "Invalid domain Bad.Domain: Page 'Not_OK' is not a host label.",
                "Duplicate domain Bad.Domain: It lists page 'ok' more than once.",
                "Duplicate domain whoiam.is: It appears more than once.",
                "Missing domain whoiam.is: It plays no role.",
                "Invalid domain whoiam.is: Its main role '' is not one of its roles.",
                "Invalid domain example.org: Its roles list holds a null.",
                "Invalid domain example.org: Its organization is blank; leave it out instead.",
                "Invalid domain example.org: Its brand is blank; leave it out instead.",
                "Missing domain example.org: Its pages list is null; leave it out or use [].",
                "Invalid product nulls: Its applications list holds a null.",
            };
            List<string> missing = expected.Where(line => !outcome.Findings.Contains(line)).ToList();
            List<string> extra = outcome.Findings.Where(line => !expected.Contains(line)).ToList();
            because.ItsTrue($"each bad value is found ({Join(missing)} missing)", missing.Count == 0);
            because.ItsTrue($"and nothing else ({Join(extra)} extra)", extra.Count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportNullListsAndLookUpWithoutThrowing()
    {
        When.A<CatalogRulesShould>("checks a document whose lists are null or hold nulls, and looks entries up in it", () => this, _ =>
        {
            CatalogRules rules = new CatalogRules();
            CatalogDocument nulls = new CatalogDocument { Applications = null!, Products = new List<ProductEntry> { null! }, Skus = null!, Bundles = null!, Domains = null! };
            List<string> findings = Describe(rules.Check(nulls));
            return new NullsOutcome(findings, nulls.Application("logger") is null && nulls.Product("x") is null && nulls.Sku("x") is null && nulls.Bundle("x") is null && nulls.Domain("x") is null,
                rules.ReservedNames(nulls).Count == HostLabel.ReservedNames.Count + HostLabel.OrganizationReservedNames.Count);
        })
        .TheTest
        .ShouldPass<NullsOutcome>((because, outcome) =>
        {
            string[] expected =
            {
                "Missing catalog: The applications list is null; leave it out or use [].",
                "Missing product #1: It is null.",
                "Missing catalog: The skus list is null; leave it out or use [].",
                "Missing catalog: The bundles list is null; leave it out or use [].",
                "Missing catalog: The domains list is null; leave it out or use [].",
            };
            because.ItsTrue($"each null list and entry is reported ({Join(outcome.Findings)})", outcome.Findings.SequenceEqual(expected));
            because.ItsTrue("lookups answer null instead of throwing", outcome.LookupsNull);
            because.ItsTrue("the reserved names are just the built-in ones", outcome.ReservedBuiltInOnly);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    internal static CatalogDocument Sound() => new CatalogDocument
    {
        Applications = new List<ApplicationEntry>
        {
            new ApplicationEntry { Handle = "identity", Name = "Identity" },
            new ApplicationEntry { Handle = "logger", Name = "Logger" },
        },
        Products = new List<ProductEntry>
        {
            new ProductEntry { Handle = "whoiam", Name = "WhoIAm", Applications = new List<string> { "identity" } },
            new ProductEntry { Handle = "lumberjack", Name = "Lumberjack", Applications = new List<string> { "logger" } },
        },
        Skus = new List<SkuEntry>
        {
            new SkuEntry { Handle = "lumberjack-1gb", Name = "1GB per workstation", Product = "lumberjack", Quantity = 1, Unit = "GB per workstation", Interval = SkuIntervals.Month },
        },
        Bundles = new List<BundleEntry>
        {
            new BundleEntry { Handle = "essential", Name = "Essential", Skus = new List<string> { "lumberjack-1gb" } },
        },
        Domains = new List<DomainEntry>
        {
            new DomainEntry { Name = "threeheadz.com", Roles = new List<string> { DomainRoles.Organization, DomainRoles.Product }, MainRole = DomainRoles.Organization, Status = DomainStatuses.Live, Pages = new List<string> { "retail", "legal" } },
            new DomainEntry { Name = "whoiam.is", Roles = new List<string> { DomainRoles.Application, DomainRoles.Product }, MainRole = DomainRoles.Product, Status = DomainStatuses.Live, Product = "whoiam", Application = "identity" },
        },
    };

    private static List<string> Describe(List<CatalogFinding> findings) => findings.Select(finding => $"{finding.Kind} {finding}").ToList();

    private static string Join(List<string> lines) => string.Join(" | ", lines);

    private sealed record SoundOutcome(List<string> Findings, bool ReservesWww, bool ReservesApplication, bool ReservesPage, bool ReservesCustomer, string? ProductName, string? MainRole, SkuEntry? Missing);

    private sealed record BrokenOutcome(List<string> MissingProduct, List<string> Duplicate, List<string> UnknownSku, List<string> Reserved, List<string> UnknownApplication);

    private sealed record FormsOutcome(List<string> Findings);

    private sealed record NullsOutcome(List<string> Findings, bool LookupsNull, bool ReservedBuiltInOnly);
}
