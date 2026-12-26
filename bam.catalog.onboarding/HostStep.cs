namespace Bam.Catalog.Onboarding;

/// <summary>
/// Adds a host entry for each application in the order (threeheadz-tracker#94, step 5): contoso.dev.whoiam.is for the
/// identity application at dev. The applications come from the bundle (bundle, its SKUs, their products, their
/// applications) or from the order's list, and each goes under the one domain that takes that application's customer
/// hosts; brands get hosts for the applications they name, and an unlisted customer gets none. A name
/// another organization holds is refused. Undo removes only the entries this step recorded, and only while they still
/// belong to the order's organization.
/// </summary>
public sealed class HostStep : IOnboardingStep
{
    /// <summary>The prefix of what this step records as created.</summary>
    public const string CreatedPrefix = "host:";

    private readonly ICatalogSource _catalog;
    private readonly IHostStore _hosts;
    private readonly HostNames _names;

    /// <summary>Makes the step.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="hosts">Where host entries are kept.</param>
    /// <param name="names">Builds host names.</param>
    public HostStep(ICatalogSource catalog, IHostStore hosts, HostNames names)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _hosts = hosts ?? throw new ArgumentNullException(nameof(hosts));
        _names = names ?? throw new ArgumentNullException(nameof(names));
    }

    /// <inheritdoc />
    public string Name => "hosts";

    /// <summary>One host the order asks for.</summary>
    /// <param name="Application">The application's handle.</param>
    /// <param name="Host">The full host name.</param>
    /// <param name="Brand">The brand's handle, for a brand host; null for the organization's own.</param>
    public sealed record PlannedHost(string Application, string Host, string? Brand);

    /// <summary>
    /// The hosts the order gets: one per application under the domain that takes its customer hosts
    /// (<see cref="DomainEntry.CustomerHosts"/>), and one per brand and application the brand names. An unlisted
    /// customer gets none, because every host name is published in certificate logs.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <returns>The hosts, in order.</returns>
    /// <exception cref="OnboardingRefusedException">The bundle, an application or its domain can't be found, or a
    /// name isn't a host label.</exception>
    public IReadOnlyList<PlannedHost> Hosts(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        CatalogDocument catalog = _catalog.Load();
        HostLabel organization = Label(order.OrganizationHandle);
        IReadOnlyList<string> applications = Applications(order, catalog);
        List<PlannedHost> hosts = new List<PlannedHost>();
        if (order.Listing != OnboardingListing.Listed)
        {
            foreach (OnboardingBrand brand in order.Brands ?? Array.Empty<OnboardingBrand>())
            {
                Label(brand.Handle);
            }
            return hosts;
        }
        foreach (string application in applications)
        {
            // A bundle's application whose product gives customers their own addresses (the Digital Operations
            // Platform's <slug>.sites.threeheadz.com) gets no host here; one the order names directly must have a
            // domain that takes customer hosts.
            bool named = (order.Applications ?? Array.Empty<string>()).Contains(application, StringComparer.Ordinal);
            if (!named && !HasCustomerHostDomain(catalog, application))
            {
                continue;
            }
            hosts.Add(new PlannedHost(application, Build(organization, CustomerHostDomain(catalog, application), order.Level), null));
        }
        foreach (OnboardingBrand brand in order.Brands ?? Array.Empty<OnboardingBrand>())
        {
            HostLabel label = Label(brand.Handle);
            foreach (string application in brand.Applications ?? Array.Empty<string>())
            {
                if (catalog.Application(application) is null)
                {
                    throw new OnboardingRefusedException($"The brand {brand.Handle} names the application {application}, which the catalog doesn't have.");
                }
                hosts.Add(new PlannedHost(application, Build(label, CustomerHostDomain(catalog, application), order.Level), brand.Handle));
            }
        }
        List<string> repeated = hosts.GroupBy(host => host.Host, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new OnboardingRefusedException($"The order asks for {string.Join(", ", repeated)} more than once.");
        }
        return hosts;
    }

    private static HostLabel Label(string handle)
    {
        if (!HostLabel.TryParse(handle, out HostLabel label))
        {
            throw new OnboardingRefusedException($"The handle '{handle}' can't be part of a host name.");
        }
        return label;
    }

    private string Build(HostLabel label, string domain, CatalogLevel level)
    {
        try
        {
            return _names.ForOrganization(label, domain, level);
        }
        catch (ArgumentException ex)
        {
            throw new OnboardingRefusedException(ex.Message);
        }
    }

    /// <summary>The applications in the order whose customers get their address from their product, not from here.</summary>
    /// <param name="order">The order.</param>
    /// <returns>Their handles.</returns>
    public IReadOnlyList<string> AddressedElsewhere(OnboardingOrder order)
    {
        CatalogDocument catalog = _catalog.Load();
        return Applications(order, catalog)
            .Where(application => !(order.Applications ?? Array.Empty<string>()).Contains(application, StringComparer.Ordinal) && !HasCustomerHostDomain(catalog, application))
            .ToList();
    }

    private static bool HasCustomerHostDomain(CatalogDocument catalog, string application) =>
        catalog.Domains.Any(domain => domain is not null && domain.CustomerHosts && domain.Application == application);

    private static string CustomerHostDomain(CatalogDocument catalog, string application)
    {
        List<DomainEntry> domains = catalog.Domains.Where(domain => domain is not null && domain.CustomerHosts && domain.Application == application).ToList();
        if (domains.Count != 1)
        {
            throw new OnboardingRefusedException(domains.Count == 0
                ? $"The application {application} has no domain that takes customer hosts."
                : $"The application {application} has {domains.Count} domains that take customer hosts ({string.Join(", ", domains.Select(domain => domain.Name))}); it needs exactly one.");
        }
        return domains[0].Name;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        List<string> changes = new List<string>();
        IReadOnlyList<PlannedHost> hosts = Hosts(order);
        if (order.Listing != OnboardingListing.Listed)
        {
            changes.Add($"No host carries the name {order.OrganizationHandle} or its brands: the customer is unlisted.");
            return changes;
        }
        foreach (string application in AddressedElsewhere(order))
        {
            changes.Add($"No host here for {application}: its product gives the customer an address.");
        }
        foreach (PlannedHost host in hosts)
        {
            HostData? existing = _hosts.Find(host.Host);
            if (existing is null)
            {
                changes.Add($"Add {host.Host} for {host.Application}.");
            }
            else if (IsOurs(existing, order, host))
            {
                changes.Add($"{host.Host} is already set up for {host.Application}.");
            }
            else
            {
                throw new OnboardingRefusedException($"{host.Host} is already held by another organization.");
            }
        }
        return changes;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming)
    {
        IReadOnlyList<PlannedHost> hosts = Hosts(order);
        List<string> created = new List<string>();
        foreach (PlannedHost host in hosts)
        {
            HostData? existing = _hosts.Find(host.Host);
            if (existing is not null)
            {
                if (!IsOurs(existing, order, host))
                {
                    throw new OnboardingStepException($"{host.Host} is already held by another organization.", created);
                }
                if (resuming)
                {
                    // An earlier attempt of this run made it before stopping: it's ours to undo.
                    created.Add(CreatedPrefix + host.Host);
                }
                continue;
            }
            try
            {
                _hosts.Add(new HostData
                {
                    Host = host.Host,
                    OrganizationHandle = order.OrganizationHandle,
                    ApplicationHandle = host.Application,
                    BrandHandle = host.Brand,
                    Level = order.Level.ToString().ToLowerInvariant(),
                    Kind = host.Brand is null ? nameof(HostKind.Organization) : nameof(HostKind.Brand),
                    Verified = true,
                });
            }
            catch (Exception ex)
            {
                throw new OnboardingStepException($"{host.Host} couldn't be added: {ex.Message}", created, ex);
            }
            created.Add(CreatedPrefix + host.Host);
        }
        return created;
    }

    /// <inheritdoc />
    /// <remarks>Hosts can always be undone: undo removes only entries that still belong to the organization.</remarks>
    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => null;

    /// <inheritdoc />
    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        foreach (string host in created.Where(item => item.StartsWith(CreatedPrefix, StringComparison.Ordinal)).Select(item => item.Substring(CreatedPrefix.Length)))
        {
            HostData? existing = _hosts.Find(host);
            if (existing is not null && existing.OrganizationHandle == order.OrganizationHandle)
            {
                _hosts.Remove(host);
            }
        }
    }

    private static bool IsOurs(HostData existing, OnboardingOrder order, PlannedHost host) =>
        existing.OrganizationHandle == order.OrganizationHandle && existing.ApplicationHandle == host.Application && existing.BrandHandle == host.Brand;

    private static IReadOnlyList<string> Applications(OnboardingOrder order, CatalogDocument catalog)
    {
        List<string> applications = new List<string>();
        if (!string.IsNullOrWhiteSpace(order.BundleHandle))
        {
            BundleEntry bundle = catalog.Bundle(order.BundleHandle) ?? throw new OnboardingRefusedException($"The catalog has no bundle {order.BundleHandle}.");
            foreach (string skuHandle in bundle.Skus)
            {
                SkuEntry sku = catalog.Sku(skuHandle) ?? throw new OnboardingRefusedException($"The bundle {bundle.Handle} names the SKU {skuHandle}, which the catalog doesn't have.");
                ProductEntry product = catalog.Product(sku.Product) ?? throw new OnboardingRefusedException($"The SKU {sku.Handle} names the product {sku.Product}, which the catalog doesn't have.");
                applications.AddRange(product.Applications);
            }
        }
        foreach (string application in order.Applications ?? Array.Empty<string>())
        {
            if (catalog.Application(application) is null)
            {
                throw new OnboardingRefusedException($"The catalog has no application {application}.");
            }
            applications.Add(application);
        }
        List<string> distinct = applications.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
        {
            throw new OnboardingRefusedException("The order names no bundle and no applications.");
        }
        return distinct;
    }
}
