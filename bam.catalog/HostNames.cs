namespace Bam.Catalog;

/// <summary>
/// Builds the host names of threeheadz-tracker#94's three URL shapes at each level:
/// <list type="bullet">
/// <item><description>a product's own site: <c>dev.whoiam.is</c>, <c>test.whoiam.is</c>, <c>www.whoiam.is</c>;</description></item>
/// <item><description>a customer on a product's domain, the organization first and then the level: <c>starbucks.dev.whoiam.is</c>, <c>starbucks.test.whoiam.is</c>, <c>starbucks.whoiam.is</c>;</description></item>
/// <item><description>an application on a domain the customer owns, in the same order: <c>id.dev.starbucks.com</c>, <c>id.test.starbucks.com</c>, <c>id.starbucks.com</c>.</description></item>
/// </list>
/// A host name picks branding and suggests an organization; it never proves who may enter.
/// </summary>
public sealed class HostNames
{
    /// <summary>The longest host name DNS allows.</summary>
    public const int MaximumLength = 253;

    /// <summary>A product's own site at a level.</summary>
    /// <param name="productDomain">The product's domain, e.g. <c>whoiam.is</c>.</param>
    /// <param name="level">The level.</param>
    /// <returns>The host name.</returns>
    /// <exception cref="ArgumentException">The domain isn't a lower-case domain name, or the level isn't defined.</exception>
    public string ForProduct(string productDomain, CatalogLevel level)
    {
        RequireDomain(productDomain, nameof(productDomain));
        string prefix = level switch
        {
            CatalogLevel.Dev => "dev",
            CatalogLevel.Test => "test",
            CatalogLevel.Prod => "www",
            _ => throw new ArgumentException($"Level {level} is not defined.", nameof(level)),
        };
        return Join(prefix + "." + productDomain);
    }

    /// <summary>An organization's (or a brand's) host on a product's domain, e.g. <c>starbucks.test.whoiam.is</c>.</summary>
    /// <param name="organization">The organization's or brand's label.</param>
    /// <param name="productDomain">The product's domain.</param>
    /// <param name="level">The level.</param>
    /// <returns>The host name.</returns>
    /// <exception cref="ArgumentException">The label isn't valid or is reserved for organizations (<see cref="HostLabel.IsReservedForOrganizations"/>), the domain isn't a lower-case domain name, or the level isn't defined.</exception>
    public string ForOrganization(HostLabel organization, string productDomain, CatalogLevel level) =>
        Under(organization, nameof(organization), organization.IsReservedForOrganizations, productDomain, nameof(productDomain), level);

    /// <summary>An application's host on a domain the customer owns, e.g. <c>id.starbucks.com</c>.</summary>
    /// <param name="application">The application's label.</param>
    /// <param name="customerDomain">The customer's domain.</param>
    /// <param name="level">The level.</param>
    /// <returns>The host name.</returns>
    /// <exception cref="ArgumentException">The label isn't valid or is reserved, the domain isn't a lower-case domain name, or the level isn't defined.</exception>
    public string ForCustomerDomain(HostLabel application, string customerDomain, CatalogLevel level) =>
        Under(application, nameof(application), application.IsReserved, customerDomain, nameof(customerDomain), level);

    /// <summary>Whether <paramref name="text"/> is a lower-case domain name of two or more labels, such as <c>whoiam.is</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it's a domain name.</returns>
    public static bool IsDomain(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaximumLength)
        {
            return false;
        }
        string[] labels = text.Split('.');
        if (labels.Length < 2 || !labels.All(HostLabel.IsWellFormed))
        {
            return false;
        }
        // A top-level domain is letters only, so an address like 10.0.0.1 is never a domain.
        return labels[^1].All(c => c is >= 'a' and <= 'z');
    }

    private static string Under(HostLabel label, string labelName, bool reserved, string domain, string domainName, CatalogLevel level)
    {
        if (!label.IsValid)
        {
            throw new ArgumentException("The label is default(HostLabel); parse one first.", labelName);
        }
        if (reserved)
        {
            throw new ArgumentException($"'{label}' is a reserved name.", labelName);
        }
        RequireDomain(domain, domainName);
        string host = level switch
        {
            CatalogLevel.Dev => $"{label}.dev.{domain}",
            CatalogLevel.Test => $"{label}.test.{domain}",
            CatalogLevel.Prod => $"{label}.{domain}",
            _ => throw new ArgumentException($"Level {level} is not defined.", nameof(level)),
        };
        return Join(host);
    }

    private static void RequireDomain(string domain, string name)
    {
        if (!IsDomain(domain))
        {
            throw new ArgumentException($"'{domain}' is not a lower-case domain name such as whoiam.is.", name);
        }
    }

    private static string Join(string host) =>
        host.Length <= MaximumLength ? host : throw new ArgumentException($"The host name would be {host.Length} characters; DNS allows {MaximumLength}.");
}
