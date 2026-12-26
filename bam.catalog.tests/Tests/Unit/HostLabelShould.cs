using Bam.Catalog;
using Bam.Test;

namespace Bam.Catalog.Tests.Unit;

[UnitTestMenu("HostLabel Should", Selector = "hostlabel")]
public class HostLabelShould : UnitTestMenuContainer
{
    [UnitTest]
    public void AcceptOnlyTheOneHostSafeForm()
    {
        When.A<HostLabelShould>("parses good labels and every kind of bad one (bamtk#515)", () => this, _ =>
        {
            string[] good = { "a", "7", "starbucks", "seattles-best", "a1-b2-c3", new string('a', 63), "ab-c", "x-n-1" };
            string[] bad = { "", "Starbucks", "star_bucks", "star.bucks", "-star", "star-", new string('a', 64), "xn--nxasmq6b", "ab--cd", "star bucks", "stärbucks", "ⅰd" };
            HostLabel parsed = HostLabel.Parse("seattles-best");
            return new FormOutcome(
                good.Where(text => !HostLabel.TryParse(text, out HostLabel label) || label.Value != text).ToList(),
                bad.Where(text => HostLabel.TryParse(text, out HostLabel _)).ToList(),
                HostLabel.TryParse(null, out HostLabel none) || none.IsValid,
                default(HostLabel).IsValid,
                default(HostLabel).Value,
                parsed == HostLabel.Parse("seattles-best"),
                parsed.ToString(),
                Throws(() => HostLabel.Parse("Star_Bucks")));
        })
        .TheTest
        .ShouldPass<FormOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every good label parses to itself ({string.Join(" ", outcome.RefusedGood)} refused)", outcome.RefusedGood.Count == 0);
            because.ItsTrue($"every bad label is refused ({string.Join(" ", outcome.AcceptedBad)} accepted)", outcome.AcceptedBad.Count == 0);
            because.ItsTrue("null doesn't parse and leaves no label", !outcome.NullParsed);
            because.ItsTrue($"default(HostLabel) isn't a label and its value is empty ('{outcome.DefaultValue}')", !outcome.DefaultIsValid && outcome.DefaultValue.Length == 0);
            because.ItsTrue("labels compare by value", outcome.EqualByValue);
            because.ItsTrue($"a label prints as itself ({outcome.Printed})", outcome.Printed == "seattles-best");
            because.ItsTrue("Parse throws on a bad label", outcome.ParseThrows);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MarkEachReservedName()
    {
        When.A<HostLabelShould>("asks whether each reserved name, and some ordinary ones, is reserved", () => this, _ =>
        {
            string[] mustBeReserved = { "dev", "test", "prod", "www", "api", "admin", "mail", "smtp", "imap", "webmail", "autodiscover", "login", "signin", "billing" };
            return new ReservedOutcome(
                HostLabel.ReservedNames.Count,
                HostLabel.ReservedNames.Where(name => !HostLabel.TryParse(name, out HostLabel label) || !label.IsReserved).ToList(),
                mustBeReserved.Where(name => !HostLabel.ReservedNames.Contains(name)).ToList(),
                new[] { "starbucks", "contoso", "lumberjack", "devs", "tests", "id", "identity" }.Where(name => HostLabel.Parse(name).IsReserved).ToList(),
                default(HostLabel).IsReserved,
                HostLabel.OrganizationReservedNames.All(name => HostLabel.Parse(name).IsReservedForOrganizations && !HostLabel.Parse(name).IsReserved),
                HostLabel.Parse("www").IsReservedForOrganizations && !HostLabel.Parse("starbucks").IsReservedForOrganizations && HostLabel.OrganizationReservedNames.Contains("id"));
        })
        .TheTest
        .ShouldPass<ReservedOutcome>((because, outcome) =>
        {
            because.ItsTrue($"each of the {outcome.Count} reserved names is a label marked reserved ({string.Join(" ", outcome.NotMarked)} not)", outcome.Count > 0 && outcome.NotMarked.Count == 0);
            because.ItsTrue($"the levels, our own hosts, mail names and sign-in names are all reserved ({string.Join(" ", outcome.Missing)} missing)", outcome.Missing.Count == 0);
            because.ItsTrue($"ordinary names aren't, even near a reserved one ({string.Join(" ", outcome.WronglyReserved)})", outcome.WronglyReserved.Count == 0);
            because.ItsTrue("default(HostLabel) isn't reserved", !outcome.DefaultReserved);
            because.ItsTrue("id and identity are reserved for organizations only", outcome.OrganizationOnly);
            because.ItsTrue("every reserved name is reserved for organizations too, and an ordinary one isn't", outcome.OrganizationCoversReserved);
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

    private sealed record FormOutcome(List<string> RefusedGood, List<string> AcceptedBad, bool NullParsed, bool DefaultIsValid, string DefaultValue, bool EqualByValue, string Printed, bool ParseThrows);

    private sealed record ReservedOutcome(int Count, List<string> NotMarked, List<string> Missing, List<string> WronglyReserved, bool DefaultReserved, bool OrganizationOnly, bool OrganizationCoversReserved);
}
