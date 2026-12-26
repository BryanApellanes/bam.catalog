using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bam.Catalog;

/// <summary>
/// Reads <c>catalog.json</c> and checks it with <see cref="CatalogRules"/>. A broken catalog stops the host at start-up,
/// like bam.sites' <c>FileSiteContentSource</c>, so a release gate sees a failed container rather than a site that is
/// "up" with the wrong map. A field the model doesn't know is refused rather than ignored, and so is a key given twice
/// (in any case), so neither a misspelt key nor a repeated one can quietly drop a value. A null list or entry is
/// reported by <see cref="CatalogRules"/>, so a loaded document never holds one.
/// </summary>
public sealed class FileCatalogSource : ICatalogSource
{
    /// <summary>The catalog file's usual name.</summary>
    public const string FileName = "catalog.json";

    /// <summary>The largest catalog file read, in bytes.</summary>
    public const int MaximumBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    private readonly string _path;
    private readonly CatalogRules _rules;

    /// <summary>Initializes the source over one file.</summary>
    /// <param name="path">The catalog file, usually <c>catalog/catalog.json</c>.</param>
    /// <param name="rules">The rules to check it with.</param>
    public FileCatalogSource(string path, CatalogRules rules)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(rules);
        _path = path;
        _rules = rules;
    }

    /// <inheritdoc />
    public CatalogDocument Load()
    {
        string name = Path.GetFileName(_path);
        FileInfo file = new FileInfo(_path);
        if (!file.Exists)
        {
            throw new CatalogException(new[] { $"There is no {name} at {_path}." });
        }
        if (file.Length > MaximumBytes)
        {
            throw new CatalogException(new[] { $"{name} is {file.Length} bytes; the most read is {MaximumBytes}." });
        }

        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new CatalogException(new[] { $"{name} can't be read: {e.Message}" });
        }

        CatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<CatalogDocument>(text, Json);
        }
        catch (JsonException e)
        {
            // The parser's message names the field and position; it never echoes values beyond the offending token.
            throw new CatalogException(new[] { $"{name} can't be read (line {(e.LineNumber ?? 0) + 1}): {e.Message}" });
        }
        if (document is null)
        {
            throw new CatalogException(new[] { $"{name} is empty." });
        }

        List<CatalogFinding> findings = _rules.Check(document);
        if (findings.Count > 0)
        {
            throw new CatalogException(findings.Select(finding => finding.ToString()).ToList(), findings);
        }
        return document;
    }
}
