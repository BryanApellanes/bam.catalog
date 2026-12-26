namespace Bam.Catalog;

/// <summary>
/// What we offer, as loaded from <c>catalog.json</c>: applications, products, SKUs, bundles and our own domains
/// (threeheadz-tracker#94). Entries link to each other by handle; <see cref="CatalogRules"/> checks the links.
/// Who our customers are never goes here: that changes at run time and lives in a database.
/// </summary>
public sealed class CatalogDocument
{
    /// <summary>Software we build and every customer shares.</summary>
    public List<ApplicationEntry> Applications { get; init; } = new List<ApplicationEntry>();

    /// <summary>The offers a customer subscribes to.</summary>
    public List<ProductEntry> Products { get; init; } = new List<ProductEntry>();

    /// <summary>Purchasable sizes of products.</summary>
    public List<SkuEntry> Skus { get; init; } = new List<SkuEntry>();

    /// <summary>Named sets of SKUs.</summary>
    public List<BundleEntry> Bundles { get; init; } = new List<BundleEntry>();

    /// <summary>Our own domains and the roles they play.</summary>
    public List<DomainEntry> Domains { get; init; } = new List<DomainEntry>();

    /// <summary>The application with this handle, or null.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The entry, or null.</returns>
    public ApplicationEntry? Application(string handle) => Find(Applications, entry => entry.Handle == handle);

    /// <summary>The product with this handle, or null.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The entry, or null.</returns>
    public ProductEntry? Product(string handle) => Find(Products, entry => entry.Handle == handle);

    /// <summary>The SKU with this handle, or null.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The entry, or null.</returns>
    public SkuEntry? Sku(string handle) => Find(Skus, entry => entry.Handle == handle);

    /// <summary>The bundle with this handle, or null.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The entry, or null.</returns>
    public BundleEntry? Bundle(string handle) => Find(Bundles, entry => entry.Handle == handle);

    /// <summary>The domain with this name, or null.</summary>
    /// <param name="name">The domain, e.g. <c>whoiam.is</c>.</param>
    /// <returns>The entry, or null.</returns>
    public DomainEntry? Domain(string name) => Find(Domains, entry => entry.Name == name);

    // A document built in code may hold a null list or entry; a lookup answers null rather than throwing.
    // FileCatalogSource never returns one: CatalogRules reports every null.
    private static T? Find<T>(List<T>? entries, Func<T, bool> match) where T : class =>
        entries?.FirstOrDefault(entry => entry is not null && match(entry));
}
