namespace Bam.Catalog;

/// <summary>Loads the catalog of what we offer.</summary>
public interface ICatalogSource
{
    /// <summary>Loads and checks the catalog.</summary>
    /// <returns>The catalog.</returns>
    /// <exception cref="CatalogException">The catalog is missing, unreadable or has problems.</exception>
    CatalogDocument Load();
}
