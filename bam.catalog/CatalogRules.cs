namespace Bam.Catalog;

/// <summary>
/// Checks a <see cref="CatalogDocument"/>: every handle is a <see cref="HostLabel"/> and appears once in its kind, no
/// application takes a reserved name or a domain's page, every link names an entry that exists, and each value is in
/// its allowed form (threeheadz-tracker#94). A null list, entry or list value is a finding too, so a document that
/// passes holds none.
/// </summary>
public sealed class CatalogRules
{
    /// <summary>Lists every problem in <paramref name="document"/>; empty when it's sound.</summary>
    /// <param name="document">The catalog.</param>
    /// <returns>One finding per problem, in the order the entries appear.</returns>
    public List<CatalogFinding> Check(CatalogDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<CatalogFinding> findings = new List<CatalogFinding>();
        List<ApplicationEntry> applications = Entries(document.Applications, "applications", "application", findings);
        List<ProductEntry> products = Entries(document.Products, "products", "product", findings);
        List<SkuEntry> skus = Entries(document.Skus, "skus", "sku", findings);
        List<BundleEntry> bundles = Entries(document.Bundles, "bundles", "bundle", findings);
        List<DomainEntry> domains = Entries(document.Domains, "domains", "domain", findings);

        HashSet<string> applicationHandles = Handles(applications.Select(entry => entry.Handle), "application", findings);
        HashSet<string> productHandles = Handles(products.Select(entry => entry.Handle), "product", findings);
        HashSet<string> skuHandles = Handles(skus.Select(entry => entry.Handle), "sku", findings);
        Handles(bundles.Select(entry => entry.Handle), "bundle", findings);
        HashSet<string> pages = new HashSet<string>(domains.SelectMany(domain => NonNull(domain.Pages)), StringComparer.Ordinal);

        foreach (ApplicationEntry application in applications)
        {
            string subject = Subject("application", application.Handle);
            RequireName(application.Name, subject, findings);
            if (HostLabel.TryParse(application.Handle, out HostLabel label) && label.IsReserved)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Reserved, subject, $"'{label}' is one of our own names."));
            }
            else if (pages.Contains(application.Handle))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Reserved, subject, $"'{application.Handle}' is already a domain's page."));
            }
            if (application.CustomerAddresses is not null && !CustomerAddressKinds.All.Contains(application.CustomerAddresses, StringComparer.Ordinal))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its customerAddresses '{application.CustomerAddresses}' is not one of {string.Join(", ", CustomerAddressKinds.All)}."));
            }
        }

        foreach (ProductEntry product in products)
        {
            string subject = Subject("product", product.Handle);
            RequireName(product.Name, subject, findings);
            List<string> uses = Values(product.Applications, "applications", subject, findings);
            if (uses.Count == 0)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It runs on no application."));
            }
            Links(uses, applicationHandles, "application", subject, findings);
        }

        foreach (SkuEntry sku in skus)
        {
            string subject = Subject("sku", sku.Handle);
            RequireName(sku.Name, subject, findings);
            Link(sku.Product, productHandles, "product", subject, findings);
            if (sku.Quantity <= 0)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its quantity is {sku.Quantity}; it must be more than zero."));
            }
            if (string.IsNullOrWhiteSpace(sku.Unit))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It has no unit."));
            }
            if (!SkuIntervals.All.Contains(sku.Interval ?? string.Empty, StringComparer.Ordinal))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its interval '{sku.Interval}' is not one of {string.Join(", ", SkuIntervals.All)}."));
            }
        }

        foreach (BundleEntry bundle in bundles)
        {
            string subject = Subject("bundle", bundle.Handle);
            RequireName(bundle.Name, subject, findings);
            List<string> contents = Values(bundle.Skus, "skus", subject, findings);
            if (contents.Count == 0)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It holds no SKU."));
            }
            foreach (string repeated in contents.GroupBy(handle => handle, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Duplicate, subject, $"It lists SKU '{repeated}' more than once."));
            }
            Links(contents, skuHandles, "SKU", subject, findings);
        }

        HashSet<string> domainNames = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, string> customerHostDomains = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DomainEntry domain in domains)
        {
            string subject = $"domain {domain.Name}";
            if (domain.CustomerHosts)
            {
                if (string.IsNullOrWhiteSpace(domain.Application))
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, "It takes customer hosts but names no application."));
                }
                else if (customerHostDomains.TryGetValue(domain.Application, out string? other))
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Duplicate, subject, $"It takes customer hosts for {domain.Application}, and so does {other}; only one domain may."));
                }
                else
                {
                    customerHostDomains[domain.Application] = domain.Name;
                }
                if (!string.IsNullOrWhiteSpace(domain.Application)
                    && applications.FirstOrDefault(entry => entry.Handle == domain.Application) is ApplicationEntry served
                    && CustomerAddressKinds.Of(served) != CustomerAddressKinds.NamedHost)
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"It takes customer hosts, but {served.Handle}'s customerAddresses is {CustomerAddressKinds.Of(served)}, not {CustomerAddressKinds.NamedHost}."));
                }
                if (domain.Status != DomainStatuses.Live)
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"It takes customer hosts but is {domain.Status}, not live."));
                }
            }
            if (!HostNames.IsDomain(domain.Name))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"'{domain.Name}' is not a lower-case domain name."));
            }
            else if (!domainNames.Add(domain.Name))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Duplicate, subject, "It appears more than once."));
            }
            List<string> roles = Values(domain.Roles, "roles", subject, findings);
            if (roles.Count == 0)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It plays no role."));
            }
            foreach (string role in roles.Where(role => !DomainRoles.All.Contains(role, StringComparer.Ordinal)))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Role '{role}' is not one of {string.Join(", ", DomainRoles.All)}."));
            }
            if (!roles.Contains(domain.MainRole ?? string.Empty, StringComparer.Ordinal))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its main role '{domain.MainRole}' is not one of its roles."));
            }
            if (!DomainStatuses.All.Contains(domain.Status ?? string.Empty, StringComparer.Ordinal))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its status '{domain.Status}' is not one of {string.Join(", ", DomainStatuses.All)}."));
            }
            if (domain.Product is not null)
            {
                Link(domain.Product, productHandles, "product", subject, findings);
            }
            if (domain.Application is not null)
            {
                Link(domain.Application, applicationHandles, "application", subject, findings);
            }
            if (domain.Organization is not null && string.IsNullOrWhiteSpace(domain.Organization))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, "Its organization is blank; leave it out instead."));
            }
            if (domain.Brand is not null && string.IsNullOrWhiteSpace(domain.Brand))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, "Its brand is blank; leave it out instead."));
            }
            HashSet<string> seenPages = new HashSet<string>(StringComparer.Ordinal);
            foreach (string page in Values(domain.Pages, "pages", subject, findings))
            {
                if (!HostLabel.TryParse(page, out _))
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Page '{page}' is not a host label."));
                }
                else if (!seenPages.Add(page))
                {
                    findings.Add(new CatalogFinding(CatalogFindingKind.Duplicate, subject, $"It lists page '{page}' more than once."));
                }
            }
        }

        foreach (ApplicationEntry application in applications.Where(entry => CustomerAddressKinds.Of(entry) == CustomerAddressKinds.NamedHost))
        {
            if (!customerHostDomains.ContainsKey(application.Handle ?? string.Empty))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, Subject("application", application.Handle), $"Its customers get named hosts, but no domain takes customer hosts for it; mark exactly one live domain of {application.Handle} customerHosts."));
            }
        }

        return findings;
    }

    /// <summary>
    /// Lists what a sound catalog leaves to a default, so a forgotten value doesn't pass unnoticed. These never refuse
    /// the catalog: <see cref="Check"/> and <see cref="FileCatalogSource"/> ignore them. Today that's an application with
    /// no <c>customerAddresses</c>, which reads as <see cref="CustomerAddressKinds.ProductHost"/> (bamtk#518).
    /// </summary>
    /// <param name="document">The catalog.</param>
    /// <returns>One <see cref="CatalogFindingKind.Defaulted"/> finding per defaulted value, in the order the entries appear.</returns>
    public List<CatalogFinding> Warnings(CatalogDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<CatalogFinding> warnings = new List<CatalogFinding>();
        foreach (ApplicationEntry application in NonNull(document.Applications).Where(entry => entry.CustomerAddresses is null))
        {
            warnings.Add(new CatalogFinding(CatalogFindingKind.Defaulted, Subject("application", application.Handle), $"It has no customerAddresses, so it's read as {CustomerAddressKinds.ProductHost}: its customers get no host of their own. Set it to say which."));
        }

        return warnings;
    }

    /// <summary>
    /// Every name no organization or brand may register as its host label: our own names
    /// (<see cref="HostLabel.ReservedNames"/> and <see cref="HostLabel.OrganizationReservedNames"/>), every
    /// application handle and every domain's pages.
    /// </summary>
    /// <param name="document">The catalog.</param>
    /// <returns>The reserved names.</returns>
    public IReadOnlySet<string> ReservedNames(CatalogDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        HashSet<string> reserved = new HashSet<string>(HostLabel.ReservedNames, StringComparer.Ordinal);
        reserved.UnionWith(HostLabel.OrganizationReservedNames);
        reserved.UnionWith(NonNull(document.Applications).Select(entry => entry.Handle).Where(handle => !string.IsNullOrEmpty(handle)));
        reserved.UnionWith(NonNull(document.Domains).SelectMany(domain => NonNull(domain.Pages)).Where(page => !string.IsNullOrEmpty(page)));
        return reserved;
    }

    private static List<T> Entries<T>(List<T>? entries, string listName, string kind, List<CatalogFinding> findings) where T : class
    {
        if (entries is null)
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.Missing, "catalog", $"The {listName} list is null; leave it out or use []."));
            return new List<T>();
        }
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] is null)
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, $"{kind} #{i + 1}", "It is null."));
            }
        }
        return entries.Where(entry => entry is not null).ToList();
    }

    private static List<string> Values(List<string>? values, string listName, string subject, List<CatalogFinding> findings)
    {
        if (values is null)
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, $"Its {listName} list is null; leave it out or use []."));
            return new List<string>();
        }
        if (values.Any(value => value is null))
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"Its {listName} list holds a null."));
        }
        return values.Where(value => value is not null).ToList();
    }

    private static HashSet<string> Handles(IEnumerable<string?> handles, string kind, List<CatalogFinding> findings)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? handle in handles)
        {
            string subject = Subject(kind, handle);
            if (string.IsNullOrEmpty(handle))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It has no handle."));
            }
            else if (!HostLabel.TryParse(handle, out _))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Invalid, subject, $"'{handle}' is not a host label (lower-case letters, digits and hyphens, 1 to {HostLabel.MaximumLength} characters)."));
            }
            else if (!seen.Add(handle))
            {
                findings.Add(new CatalogFinding(CatalogFindingKind.Duplicate, subject, $"Another {kind} already has the handle '{handle}'."));
            }
        }
        return seen;
    }

    private static void Links(List<string> handles, HashSet<string> known, string kind, string subject, List<CatalogFinding> findings)
    {
        foreach (string handle in handles)
        {
            Link(handle, known, kind, subject, findings);
        }
    }

    private static void Link(string? handle, HashSet<string> known, string kind, string subject, List<CatalogFinding> findings)
    {
        if (string.IsNullOrEmpty(handle))
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, $"It names no {kind}."));
        }
        else if (!known.Contains(handle))
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.UnknownReference, subject, $"It names {kind} '{handle}', which the catalog doesn't define."));
        }
    }

    private static void RequireName(string? name, string subject, List<CatalogFinding> findings)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            findings.Add(new CatalogFinding(CatalogFindingKind.Missing, subject, "It has no name."));
        }
    }

    private static string Subject(string kind, string? handle) => string.IsNullOrEmpty(handle) ? $"{kind} (no handle)" : $"{kind} {handle}";

    private static List<T> NonNull<T>(IEnumerable<T?>? items) where T : class => (items ?? Enumerable.Empty<T?>()).Where(item => item is not null).Select(item => item!).ToList();
}
