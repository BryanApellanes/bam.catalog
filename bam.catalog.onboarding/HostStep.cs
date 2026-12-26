namespace Bam.Catalog.Onboarding;

/// <summary>
/// Adds a host entry for each application in the order (threeheadz-tracker#94, step 5): contoso.dev.whoiam.is for the
/// identity application at dev. The applications come from the bundle (bundle, its SKUs, their products, their
/// applications) or from the order's list, and each goes under the one catalog domain whose application it is. A name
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

    /// <summary>The host each application in the order gets.</summary>
    /// <param name="order">The order.</param>
    /// <returns>Application handle and host name, in order.</returns>
    /// <exception cref="OnboardingRefusedException">The bundle, an application or its domain can't be found.</exception>
    public IReadOnlyList<KeyValuePair<string, string>> Hosts(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        CatalogDocument catalog = _catalog.Load();
        if (!HostLabel.TryParse(order.OrganizationHandle, out HostLabel label))
        {
            throw new OnboardingRefusedException($"The handle '{order.OrganizationHandle}' can't be part of a host name.");
        }
        List<KeyValuePair<string, string>> hosts = new List<KeyValuePair<string, string>>();
        foreach (string application in Applications(order, catalog))
        {
            List<DomainEntry> domains = catalog.Domains.Where(domain => domain?.Application == application).ToList();
            if (domains.Count != 1)
            {
                throw new OnboardingRefusedException(domains.Count == 0
                    ? $"The application {application} has no domain in the catalog to put customers under."
                    : $"The application {application} has {domains.Count} domains in the catalog ({string.Join(", ", domains.Select(domain => domain.Name))}); it needs exactly one.");
            }
            try
            {
                hosts.Add(new KeyValuePair<string, string>(application, _names.ForOrganization(label, domains[0].Name, order.Level)));
            }
            catch (ArgumentException ex)
            {
                throw new OnboardingRefusedException(ex.Message);
            }
        }
        return hosts;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming)
    {
        List<string> changes = new List<string>();
        foreach (KeyValuePair<string, string> host in Hosts(order))
        {
            HostData? existing = _hosts.Find(host.Value);
            if (existing is null)
            {
                changes.Add($"Add {host.Value} for {host.Key}.");
            }
            else if (IsOurs(existing, order, host.Key))
            {
                changes.Add($"{host.Value} is already set up for {host.Key}.");
            }
            else
            {
                throw new OnboardingRefusedException($"{host.Value} is already held by another organization.");
            }
        }
        return changes;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming)
    {
        IReadOnlyList<KeyValuePair<string, string>> hosts = Hosts(order);
        List<string> created = new List<string>();
        foreach (KeyValuePair<string, string> host in hosts)
        {
            HostData? existing = _hosts.Find(host.Value);
            if (existing is not null)
            {
                if (!IsOurs(existing, order, host.Key))
                {
                    throw new OnboardingStepException($"{host.Value} is already held by another organization.", created);
                }
                if (resuming)
                {
                    // An earlier attempt of this run made it before stopping: it's ours to undo.
                    created.Add(CreatedPrefix + host.Value);
                }
                continue;
            }
            try
            {
                _hosts.Add(new HostData
                {
                    Host = host.Value,
                    OrganizationHandle = order.OrganizationHandle,
                    ApplicationHandle = host.Key,
                    Level = order.Level.ToString().ToLowerInvariant(),
                    Kind = nameof(HostKind.Organization),
                    Verified = true,
                });
            }
            catch (Exception ex)
            {
                throw new OnboardingStepException($"{host.Value} couldn't be added: {ex.Message}", created, ex);
            }
            created.Add(CreatedPrefix + host.Value);
        }
        return created;
    }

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

    private static bool IsOurs(HostData existing, OnboardingOrder order, string application) =>
        existing.OrganizationHandle == order.OrganizationHandle && existing.ApplicationHandle == application;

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
