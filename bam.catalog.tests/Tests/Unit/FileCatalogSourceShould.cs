using Bam.Catalog;
using Bam.Test;

namespace Bam.Catalog.Tests.Unit;

[UnitTestMenu("FileCatalogSource Should", Selector = "catalogfile")]
public class FileCatalogSourceShould : UnitTestMenuContainer
{
    [UnitTest]
    public void LoadASoundCatalogFile()
    {
        When.A<FileCatalogSourceShould>("loads the sample catalog from TestData (bamtk#515)", () => this, _ =>
        {
            CatalogDocument document = new FileCatalogSource(Path.Combine(AppContext.BaseDirectory, "TestData", FileCatalogSource.FileName), new CatalogRules()).Load();
            return new LoadOutcome(document.Applications.Count, document.Products.Count, document.Skus.Count, document.Bundles.Count, document.Domains.Count,
                document.Sku("lumberjack-1gb-workstation")?.Quantity, document.Domain("threeheadz.com")?.Pages.Count, document.Application("identity")?.Description,
                document.Domain("threeheadz.com")?.Organization, document.Domain("lumberjack.live")?.Brand, document.Domain("whoiam.is")?.Brand);
        })
        .TheTest
        .ShouldPass<LoadOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every entry is read ({outcome.Applications}/{outcome.Products}/{outcome.Skus}/{outcome.Bundles}/{outcome.Domains})", outcome.Applications == 4 && outcome.Products == 3 && outcome.Skus == 2 && outcome.Bundles == 1 && outcome.Domains == 5);
            because.ItsTrue($"values come through ({outcome.Quantity}, {outcome.Pages}, {outcome.Description})", outcome.Quantity == 1m && outcome.Pages == 6 && outcome.Description == "People and their accounts");
            because.ItsTrue($"a domain's organization and brand come through, and are null when left out ({outcome.Organization}, {outcome.Brand}, {outcome.NoBrand})", outcome.Organization == "Three Headz" && outcome.Brand == "Lumberjack" && outcome.NoBrand is null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAMissingUnreadableOrBrokenFile()
    {
        When.A<FileCatalogSourceShould>("loads a missing file, bad JSON, an unknown field, an empty file, an oversized file and a catalog with broken links", () => this, _ =>
        {
            DirectoryInfo folder = Directory.CreateTempSubdirectory("catalog-");
            try
            {
                string missing = Problem(Path.Combine(folder.FullName, "none.json"));
                string badJson = Problem(Write(folder, "bad.json", "{\n  \"applications\": [\n    { \"handle\": \"logger\", \n"));
                string unknownField = Problem(Write(folder, "unknown.json", "{ \"applications\": [ { \"handle\": \"logger\", \"name\": \"Logger\", \"colour\": \"red\" } ] }"));
                string empty = Problem(Write(folder, "null.json", "null"));
                string big = Problem(Write(folder, "big.json", "{ \"applications\": [] }" + new string(' ', FileCatalogSource.MaximumBytes)));
                string repeated = Problem(Write(folder, "repeated.json", "{ \"domains\": [ { \"name\": \"threeheadz.com\", \"roles\": [ \"organization\" ], \"mainRole\": \"organization\", \"status\": \"live\", \"pages\": [ \"retail\" ] } ], \"domains\": [] }"));
                string repeatedCase = Problem(Write(folder, "case.json", "{ \"domains\": [ { \"name\": \"threeheadz.com\", \"roles\": [ \"organization\" ], \"mainRole\": \"organization\", \"status\": \"live\", \"pages\": [ \"retail\" ], \"Pages\": [] } ] }"));
                string nullList = Problem(Write(folder, "nulllist.json", "{ \"applications\": null }"));
                string nullEntry = Problem(Write(folder, "nullentry.json", "{ \"products\": [ null ] }"));
                string nullRole = Problem(Write(folder, "nullrole.json", "{ \"domains\": [ { \"name\": \"example.org\", \"roles\": [ \"unused\", null ], \"mainRole\": \"unused\", \"status\": \"reserved\" } ] }"));
                string nullPages = Problem(Write(folder, "nullpages.json", "{ \"domains\": [ { \"name\": \"example.org\", \"roles\": [ \"unused\" ], \"mainRole\": \"unused\", \"status\": \"reserved\", \"pages\": null } ] }"));
                string locked = LockedProblem(Write(folder, "locked.json", "{}"));
                CatalogException? broken = Exception(Write(folder, "broken.json", "{ \"products\": [ { \"handle\": \"lumberjack\", \"name\": \"Lumberjack\", \"applications\": [ \"logger\" ] } ] }"));
                return new RefusalOutcome(missing, badJson, unknownField, empty, big, broken?.Findings.Count ?? 0, broken?.Findings.FirstOrDefault()?.Kind, broken?.Message ?? string.Empty)
                {
                    Repeated = repeated, RepeatedCase = repeatedCase, NullList = nullList, NullEntry = nullEntry, NullRole = nullRole, NullPages = nullPages, Locked = locked,
                };
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        })
        .TheTest
        .ShouldPass<RefusalOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a missing file is refused ({outcome.Missing})", outcome.Missing.StartsWith("There is no none.json", StringComparison.Ordinal));
            because.ItsTrue($"bad JSON is refused with its line ({outcome.BadJson})", outcome.BadJson.StartsWith("bad.json can't be read (line ", StringComparison.Ordinal));
            because.ItsTrue($"an unknown field is refused, naming it ({outcome.UnknownField})", outcome.UnknownField.StartsWith("unknown.json can't be read", StringComparison.Ordinal) && outcome.UnknownField.Contains("colour", StringComparison.Ordinal));
            because.ItsTrue($"an empty catalog is refused ({outcome.Empty})", outcome.Empty == "null.json is empty.");
            because.ItsTrue($"an oversized file is refused before it's read ({outcome.Big})", outcome.Big.StartsWith("big.json is ", StringComparison.Ordinal) && outcome.Big.EndsWith($"the most read is {FileCatalogSource.MaximumBytes}.", StringComparison.Ordinal));
            because.ItsTrue($"broken links are refused with the rule findings ({outcome.BrokenCount}, {outcome.BrokenKind})", outcome.BrokenCount == 1 && outcome.BrokenKind == CatalogFindingKind.UnknownReference);
            because.ItsTrue("and the message lists them", outcome.BrokenMessage.Contains("- product lumberjack: It names application 'logger'", StringComparison.Ordinal));
            because.ItsTrue($"a key given twice is refused, so the first copy can't be dropped ({outcome.Repeated})", outcome.Repeated.StartsWith("repeated.json can't be read", StringComparison.Ordinal));
            because.ItsTrue($"so is the same key in another case ({outcome.RepeatedCase})", outcome.RepeatedCase.StartsWith("case.json can't be read", StringComparison.Ordinal));
            because.ItsTrue($"a null list is refused ({outcome.NullList})", outcome.NullList == "catalog: The applications list is null; leave it out or use [].");
            because.ItsTrue($"a null entry is refused ({outcome.NullEntry})", outcome.NullEntry == "product #1: It is null.");
            because.ItsTrue($"a null role is refused ({outcome.NullRole})", outcome.NullRole == "domain example.org: Its roles list holds a null.");
            because.ItsTrue($"a null pages list is refused ({outcome.NullPages})", outcome.NullPages == "domain example.org: Its pages list is null; leave it out or use [].");
            because.ItsTrue($"a file that can't be opened is a CatalogException, not a raw IO error ({outcome.Locked})", outcome.Locked.StartsWith("locked.json can't be read: ", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string Write(DirectoryInfo folder, string name, string text)
    {
        string path = Path.Combine(folder.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Problem(string path) => Exception(path)?.Problems.FirstOrDefault() ?? "(loaded)";

    // Makes the file unreadable the way each OS allows: Windows enforces a share lock, Linux and macOS a mode with
    // no read permission (CI runs as a non-root user, so the mode holds).
    private static string LockedProblem(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using FileStream held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return Problem(path);
        }
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            return Problem(path);
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static CatalogException? Exception(string path)
    {
        try
        {
            new FileCatalogSource(path, new CatalogRules()).Load();
            return null;
        }
        catch (CatalogException e)
        {
            return e;
        }
    }

    private sealed record LoadOutcome(int Applications, int Products, int Skus, int Bundles, int Domains, decimal? Quantity, int? Pages, string? Description, string? Organization, string? Brand, string? NoBrand);

    private sealed record RefusalOutcome(string Missing, string BadJson, string UnknownField, string Empty, string Big, int BrokenCount, CatalogFindingKind? BrokenKind, string BrokenMessage)
    {
        public string Repeated { get; init; } = string.Empty;

        public string RepeatedCase { get; init; } = string.Empty;

        public string NullList { get; init; } = string.Empty;

        public string NullEntry { get; init; } = string.Empty;

        public string NullRole { get; init; } = string.Empty;

        public string NullPages { get; init; } = string.Empty;

        public string Locked { get; init; } = string.Empty;
    }
}
