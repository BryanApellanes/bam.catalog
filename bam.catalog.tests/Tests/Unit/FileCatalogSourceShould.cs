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
                document.Sku("lumberjack-1gb-workstation")?.Quantity, document.Domain("threeheadz.com")?.Pages.Count, document.Application("identity")?.Description);
        })
        .TheTest
        .ShouldPass<LoadOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every entry is read ({outcome.Applications}/{outcome.Products}/{outcome.Skus}/{outcome.Bundles}/{outcome.Domains})", outcome.Applications == 4 && outcome.Products == 3 && outcome.Skus == 2 && outcome.Bundles == 1 && outcome.Domains == 5);
            because.ItsTrue($"values come through ({outcome.Quantity}, {outcome.Pages}, {outcome.Description})", outcome.Quantity == 1m && outcome.Pages == 6 && outcome.Description == "People and their accounts");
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
                CatalogException? broken = Exception(Write(folder, "broken.json", "{ \"products\": [ { \"handle\": \"lumberjack\", \"name\": \"Lumberjack\", \"applications\": [ \"logger\" ] } ] }"));
                return new RefusalOutcome(missing, badJson, unknownField, empty, big, broken?.Findings.Count ?? 0, broken?.Findings.FirstOrDefault()?.Kind, broken?.Message ?? string.Empty);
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

    private sealed record LoadOutcome(int Applications, int Products, int Skus, int Bundles, int Domains, decimal? Quantity, int? Pages, string? Description);

    private sealed record RefusalOutcome(string Missing, string BadJson, string UnknownField, string Empty, string Big, int BrokenCount, CatalogFindingKind? BrokenKind, string BrokenMessage);
}
