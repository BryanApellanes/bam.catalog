namespace Bam.Catalog;

/// <summary>Thrown when a catalog can't be used: it's missing, unreadable, or <see cref="CatalogRules"/> found problems.</summary>
public sealed class CatalogException : Exception
{
    /// <summary>Initializes the exception with every problem found.</summary>
    /// <param name="problems">One line per problem. At least one.</param>
    /// <param name="findings">The rule findings behind them, if any.</param>
    public CatalogException(IReadOnlyList<string> problems, IReadOnlyList<CatalogFinding>? findings = null)
        : base("The catalog can't be used:" + Environment.NewLine + string.Join(Environment.NewLine, problems.Select(problem => "- " + problem)))
    {
        Problems = problems;
        Findings = findings ?? Array.Empty<CatalogFinding>();
    }

    /// <summary>One line per problem.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>The rule findings, empty when the file couldn't be read at all.</summary>
    public IReadOnlyList<CatalogFinding> Findings { get; }
}
