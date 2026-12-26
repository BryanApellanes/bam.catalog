using Bam.Catalog;
using Bam.Test;

namespace Bam.Catalog.Tests.Unit;

[UnitTestMenu("HostNames Should", Selector = "hostnames")]
public class HostNamesShould : UnitTestMenuContainer
{
    [UnitTest]
    public void BuildEachShapeAtEachLevel()
    {
        When.A<HostNamesShould>("builds a product site, a customer on a product's domain, and an application on a customer's domain at dev, test and prod (bamtk#515)", () => this, _ =>
        {
            HostNames names = new HostNames();
            HostLabel starbucks = HostLabel.Parse("starbucks");
            HostLabel identity = HostLabel.Parse("identity");
            CatalogLevel[] levels = { CatalogLevel.Dev, CatalogLevel.Test, CatalogLevel.Prod };
            return new ShapesOutcome(
                levels.Select(level => names.ForProduct("whoiam.is", level)).ToList(),
                levels.Select(level => names.ForOrganization(starbucks, "whoiam.is", level)).ToList(),
                levels.Select(level => names.ForCustomerDomain(identity, "starbucks.com", level)).ToList(),
                names.ForOrganization(HostLabel.Parse("contoso"), "threeheadz.com", CatalogLevel.Prod),
                names.ForCustomerDomain(HostLabel.Parse("assistant"), "threeheadz.com", CatalogLevel.Prod),
                names.ForCustomerDomain(HostLabel.Parse("id"), "starbucks.com", CatalogLevel.Prod));
        })
        .TheTest
        .ShouldPass<ShapesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a product's site is dev, test and www ({string.Join(" ", outcome.Product)})", outcome.Product.SequenceEqual(new[] { "dev.whoiam.is", "test.whoiam.is", "www.whoiam.is" }));
            because.ItsTrue($"a customer comes first, then the level ({string.Join(" ", outcome.Organization)})", outcome.Organization.SequenceEqual(new[] { "starbucks.dev.whoiam.is", "starbucks.test.whoiam.is", "starbucks.whoiam.is" }));
            because.ItsTrue($"an application on a customer's domain follows the same order ({string.Join(" ", outcome.CustomerDomain)})", outcome.CustomerDomain.SequenceEqual(new[] { "identity.dev.starbucks.com", "identity.test.starbucks.com", "identity.starbucks.com" }));
            because.ItsTrue($"threeheadz.com carries a customer ({outcome.Contoso})", outcome.Contoso == "contoso.threeheadz.com");
            because.ItsTrue($"and our own application ({outcome.Assistant})", outcome.Assistant == "assistant.threeheadz.com");
            because.ItsTrue($"the design's own example works ({outcome.DesignExample})", outcome.DesignExample == "id.starbucks.com");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseReservedLabelsBadDomainsAndUnparsedLabels()
    {
        When.A<HostNamesShould>("asks for hosts with a reserved label, an unparsed label, bad domains, an undefined level and an overlong name", () => this, _ =>
        {
            HostNames names = new HostNames();
            HostLabel starbucks = HostLabel.Parse("starbucks");
            string[] badDomains = { "", "whoiam", "WhoIAm.is", "whoiam.is.", ".whoiam.is", "who_iam.is", "10.0.0.1", "whoiam..is", "xn--80ak6aa92e.com" };
            // 3 x 63 + 50 + 4 dots/".com" = 246 characters: a domain, but "starbucks.dev." makes a 260-character host.
            string longDomain = string.Join(".", Enumerable.Repeat(new string('a', 63), 3)) + "." + new string('b', 50) + ".com";
            return new RefusalOutcome(
                Throws(() => names.ForOrganization(HostLabel.Parse("www"), "whoiam.is", CatalogLevel.Prod)),
                Throws(() => names.ForCustomerDomain(HostLabel.Parse("admin"), "starbucks.com", CatalogLevel.Prod)),
                Throws(() => names.ForOrganization(HostLabel.Parse("id"), "whoiam.is", CatalogLevel.Prod)) && Throws(() => names.ForOrganization(HostLabel.Parse("identity"), "whoiam.is", CatalogLevel.Test)),
                Throws(() => names.ForOrganization(default, "whoiam.is", CatalogLevel.Prod)),
                badDomains.Where(domain => !Throws(() => names.ForOrganization(starbucks, domain, CatalogLevel.Prod)) || !Throws(() => names.ForProduct(domain, CatalogLevel.Prod))).ToList(),
                Throws(() => names.ForProduct("whoiam.is", (CatalogLevel)7)),
                Throws(() => names.ForOrganization(starbucks, "whoiam.is", (CatalogLevel)7)),
                HostNames.IsDomain(longDomain),
                Throws(() => names.ForOrganization(starbucks, longDomain, CatalogLevel.Dev)));
        })
        .TheTest
        .ShouldPass<RefusalOutcome>((because, outcome) =>
        {
            because.ItsTrue("a reserved organization label is refused", outcome.ReservedOrganization);
            because.ItsTrue("a reserved application label is refused", outcome.ReservedApplication);
            because.ItsTrue("id and identity are refused for an organization on our domain (id.starbucks.com stays allowed for an application)", outcome.OrganizationOnly);
            because.ItsTrue("default(HostLabel) is refused", outcome.DefaultLabel);
            because.ItsTrue($"each bad domain is refused ({string.Join(" ", outcome.AcceptedDomains)} accepted)", outcome.AcceptedDomains.Count == 0);
            because.ItsTrue("an undefined level is refused for a product", outcome.BadLevelProduct);
            because.ItsTrue("and for a customer", outcome.BadLevelOrganization);
            because.ItsTrue("a 246-character domain is a domain", outcome.LongIsDomain);
            because.ItsTrue("but a host past 253 characters is refused", outcome.TooLong);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private sealed record ShapesOutcome(List<string> Product, List<string> Organization, List<string> CustomerDomain, string Contoso, string Assistant, string DesignExample);

    private sealed record RefusalOutcome(bool ReservedOrganization, bool ReservedApplication, bool OrganizationOnly, bool DefaultLabel, List<string> AcceptedDomains, bool BadLevelProduct, bool BadLevelOrganization, bool LongIsDomain, bool TooLong);
}
