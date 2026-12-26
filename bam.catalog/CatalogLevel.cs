namespace Bam.Catalog;

/// <summary>The level a host name is for. Every product has dev, test and production sites.</summary>
public enum CatalogLevel
{
    /// <summary>Development: <c>dev.whoiam.is</c>.</summary>
    Dev,

    /// <summary>Test: <c>test.whoiam.is</c>.</summary>
    Test,

    /// <summary>Production: <c>www.whoiam.is</c>; the bare domain redirects to it.</summary>
    Prod,
}
