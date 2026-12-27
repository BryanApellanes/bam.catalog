namespace Bam.Catalog;

/// <summary>What kind of problem a <see cref="CatalogFinding"/> is.</summary>
public enum CatalogFindingKind
{
    /// <summary>A required value is missing.</summary>
    Missing,

    /// <summary>A value isn't in its allowed form.</summary>
    Invalid,

    /// <summary>A handle or domain appears twice.</summary>
    Duplicate,

    /// <summary>A handle takes a reserved name.</summary>
    Reserved,

    /// <summary>An entry links to a handle the catalog doesn't define.</summary>
    UnknownReference,

    /// <summary>A value is left out and its default applies. Only <see cref="CatalogRules.Warnings"/> gives this kind; it never refuses a catalog.</summary>
    Defaulted,
}

/// <summary>One problem <see cref="CatalogRules"/> found.</summary>
/// <param name="Kind">The kind of problem.</param>
/// <param name="Subject">The entry it's about, e.g. <c>sku lumberjack-1gb</c>.</param>
/// <param name="Message">What's wrong, in a sentence.</param>
public sealed record CatalogFinding(CatalogFindingKind Kind, string Subject, string Message)
{
    /// <inheritdoc />
    public override string ToString() => $"{Subject}: {Message}";
}
