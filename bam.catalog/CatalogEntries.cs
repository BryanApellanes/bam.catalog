namespace Bam.Catalog;

/// <summary>
/// Software we build once and every customer shares, named for what it does (threeheadz-tracker#94). The public never
/// sees an application's name; it sees brands and products.
/// </summary>
public sealed record ApplicationEntry
{
    /// <summary>The application's handle, a <see cref="HostLabel"/>: it can become a host name such as <c>assistant.threeheadz.com</c>.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The application's internal name, e.g. "Logger".</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>What it does, in a sentence. Optional.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// How the application addresses its customers: one of <see cref="CustomerAddressKinds"/>
    /// (threeheadz-tracker#94, revision 13, Customer addresses). Left out, it reads as
    /// <see cref="CustomerAddressKinds.ProductHost"/>, the one that puts no customer's name in a host; use
    /// <see cref="CustomerAddressKinds.Of"/> to read it.
    /// </summary>
    public string? CustomerAddresses { get; init; }
}

/// <summary>The ways an application can address its customers (<see cref="ApplicationEntry.CustomerAddresses"/>).</summary>
public static class CustomerAddressKinds
{
    /// <summary>
    /// Customers get <c>{name}.{domain}</c> on the one live domain of this application marked
    /// <see cref="DomainEntry.CustomerHosts"/>, such as contoso.whoiam.is for <c>identity</c>.
    /// </summary>
    public const string NamedHost = "named-host";

    /// <summary>The application gives its customers their addresses itself, as the platform's <c>sites.threeheadz.com</c> does.</summary>
    public const string Application = "application";

    /// <summary>
    /// Customers use the product's own host, and no host carries their name unless they bring their own domain. The
    /// value used when an application leaves it out.
    /// </summary>
    public const string ProductHost = "product-host";

    /// <summary>Every value, in the spelling a catalog uses.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { NamedHost, Application, ProductHost };

    /// <summary>How <paramref name="application"/> addresses its customers, reading a missing value as <see cref="ProductHost"/>.</summary>
    /// <param name="application">The application.</param>
    /// <returns>Its value as written, or <see cref="ProductHost"/>.</returns>
    public static string Of(ApplicationEntry application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return application.CustomerAddresses ?? ProductHost;
    }
}

/// <summary>The named offer a customer subscribes to, built from one or more applications.</summary>
public sealed record ProductEntry
{
    /// <summary>The product's handle, a <see cref="HostLabel"/>.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The name on a price list, e.g. "Lumberjack".</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The handles of the applications it runs on. At least one.</summary>
    public List<string> Applications { get; init; } = new List<string>();
}

/// <summary>One purchasable size of a product: a quantity, a unit and a billing interval, e.g. 1 "GB per workstation" a month.</summary>
public sealed record SkuEntry
{
    /// <summary>The SKU's handle, a <see cref="HostLabel"/>.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The name on an invoice line.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The handle of the product it sizes.</summary>
    public string Product { get; init; } = string.Empty;

    /// <summary>How many units. More than zero.</summary>
    public decimal Quantity { get; init; }

    /// <summary>What a unit is, e.g. "GB per workstation".</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>How often it's billed: one of <see cref="SkuIntervals"/>.</summary>
    public string Interval { get; init; } = string.Empty;
}

/// <summary>The billing intervals a <see cref="SkuEntry"/> may name.</summary>
public static class SkuIntervals
{
    /// <summary>Billed once.</summary>
    public const string Once = "once";

    /// <summary>Billed every month.</summary>
    public const string Month = "month";

    /// <summary>Billed every year.</summary>
    public const string Year = "year";

    /// <summary>Every interval, in the spelling a catalog uses.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Once, Month, Year };
}

/// <summary>A named set of SKUs sold together. A customer subscribes to one bundle.</summary>
public sealed record BundleEntry
{
    /// <summary>The bundle's handle, a <see cref="HostLabel"/>.</summary>
    public string Handle { get; init; } = string.Empty;

    /// <summary>The bundle's name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The handles of its SKUs. At least one, none repeated.</summary>
    public List<string> Skus { get; init; } = new List<string>();
}

/// <summary>
/// One domain we hold and every role it plays. A domain can play several (threeheadz.com is an organization and a
/// product), so it lists them all and marks one as main.
/// </summary>
public sealed record DomainEntry
{
    /// <summary>The registered domain, lower case, e.g. <c>whoiam.is</c>.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Every role the domain plays: each one of <see cref="DomainRoles"/>. At least one.</summary>
    public List<string> Roles { get; init; } = new List<string>();

    /// <summary>The role it's mainly known for: one of <see cref="Roles"/>.</summary>
    public string MainRole { get; init; } = string.Empty;

    /// <summary>Whether it's in use: one of <see cref="DomainStatuses"/>.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The organization the domain belongs to, by name (e.g. "Three Headz"), if it isn't ours.</summary>
    public string? Organization { get; init; }

    /// <summary>The brand the public knows the domain by (e.g. "Lumberjack"), if any.</summary>
    public string? Brand { get; init; }

    /// <summary>The handle of the product it presents, if any.</summary>
    public string? Product { get; init; }

    /// <summary>The handle of the application it serves, if any.</summary>
    public string? Application { get; init; }

    /// <summary>
    /// Whether customers of <see cref="Application"/> get host names under this domain (contoso.whoiam.is). Only a
    /// <see cref="CustomerAddressKinds.NamedHost"/> application's domain may say so; such an application needs exactly
    /// one, and it must be live (threeheadz-tracker#94, revision 13, Customer addresses).
    /// </summary>
    public bool CustomerHosts { get; init; }

    /// <summary>
    /// Subdomains that are pages of this site rather than customers or applications, e.g. <c>retail</c> under
    /// threeheadz.com. Their names are reserved, so nobody can register them as handles.
    /// </summary>
    public List<string> Pages { get; init; } = new List<string>();
}

/// <summary>The roles a <see cref="DomainEntry"/> may play.</summary>
public static class DomainRoles
{
    /// <summary>The domain stands for an organization, e.g. threeheadz.com.</summary>
    public const string Organization = "organization";

    /// <summary>A name the public knows.</summary>
    public const string Brand = "brand";

    /// <summary>Software that runs.</summary>
    public const string Application = "application";

    /// <summary>An offer on a price list.</summary>
    public const string Product = "product";

    /// <summary>A feature of another application, not an application of its own.</summary>
    public const string Feature = "feature";

    /// <summary>A store selling things that aren't ours.</summary>
    public const string Store = "store";

    /// <summary>A showcase of demos.</summary>
    public const string Showcase = "showcase";

    /// <summary>Held, with nothing on it yet.</summary>
    public const string Unused = "unused";

    /// <summary>Every role, in the spelling a catalog uses.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Organization, Brand, Application, Product, Feature, Store, Showcase, Unused };
}

/// <summary>Whether a <see cref="DomainEntry"/> is in use.</summary>
public static class DomainStatuses
{
    /// <summary>Serving its site.</summary>
    public const string Live = "live";

    /// <summary>Built or planned, set aside for now.</summary>
    public const string Parked = "parked";

    /// <summary>Held for later use.</summary>
    public const string Reserved = "reserved";

    /// <summary>Held, with no plan yet.</summary>
    public const string Unused = "unused";

    /// <summary>Every status, in the spelling a catalog uses.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Live, Parked, Reserved, Unused };
}
