using Bam.Protocol.Claims;
namespace Bam.Catalog.Onboarding;

/// <summary>
/// Gives the customer its addresses, reading each application's <c>customerAddresses</c> (threeheadz-tracker#94,
/// revision 13, Customer addresses, step 5):
/// <list type="bullet">
/// <item>a <c>named-host</c> application gets <c>{name}.{domain}</c> for the organization and each brand that asks,
/// on its one customer-host domain, but only for a listed customer;</item>
/// <item>an <c>application</c> or <c>product-host</c> application gets a stated "no host here" line, never a refusal;</item>
/// <item>an unlisted customer gets no host containing its name, and the plan says so;</item>
/// <item>a customer's own domain becomes a pending proof, never a host row (the proof is bam.sites#345).</item>
/// </list>
/// It refuses only what the order asks for and the catalog can't give: a brand host on an application that isn't
/// <c>named-host</c>, an own domain on an <c>application</c> application or under one of our domains, and any own
/// domain on an unlisted order. The listing answer that counts when anything is written is the stored one (a missing
/// answer means unlisted), and unlisted wins over the order. While the organization step hasn't applied, a preview with
/// no answer stored yet for the claim's tenant uses the order's answer, since that step records it first: an apply that
/// stopped between the claim and the answer then resumes (bam.catalog#7 review rounds 2 and 3). Once it has applied, a
/// missing answer reads as unlisted in preview too, so plan and apply agree. Undo removes only the hosts and proofs this step recorded,
/// and only while they still belong to the tenant the organization's claim holds, and its result's notes list the
/// customer-domain blocks the release step must remove.
/// </summary>
public sealed class HostStep : IOnboardingStep, IJournaledStep, IUndoNotes, IUndoTenant, IAppliedStepsPreview
{
    /// <summary>The prefix of a host this step added.</summary>
    public const string CreatedPrefix = "host:";

    /// <summary>The prefix of a pending proof this step issued.</summary>
    public const string ProofPrefix = "proof:";

    private readonly ICatalogSource _catalog;
    private readonly IHostStore _hosts;
    private readonly HostNames _names;
    private readonly INameClaims _claims;
    private readonly IListingAnswers _answers;
    private readonly IDomainProofs _proofs;

    /// <summary>Makes the step.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="hosts">Where host entries are kept.</param>
    /// <param name="names">Builds host names.</param>
    /// <param name="claims">The name claims, which say which tenant this order's organization is.</param>
    /// <param name="answers">The stored listing answers.</param>
    /// <param name="proofs">Where pending domain proofs are kept.</param>
    internal HostStep(ICatalogSource catalog, IHostStore hosts, HostNames names, INameClaims claims, IListingAnswers answers, IDomainProofs proofs)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _hosts = hosts ?? throw new ArgumentNullException(nameof(hosts));
        _names = names ?? throw new ArgumentNullException(nameof(names));
        _claims = claims ?? throw new ArgumentNullException(nameof(claims));
        _answers = answers ?? throw new ArgumentNullException(nameof(answers));
        _proofs = proofs ?? throw new ArgumentNullException(nameof(proofs));
    }

    /// <inheritdoc />
    public string Name => "hosts";

    /// <summary>One host the order gets.</summary>
    /// <param name="Application">The application's handle.</param>
    /// <param name="Host">The full host name.</param>
    /// <param name="Brand">The brand's handle, for a brand host; null for the organization's own.</param>
    public sealed record PlannedHost(string Application, string Host, string? Brand);

    /// <summary>One pending proof the order gets.</summary>
    /// <param name="Application">The application the domain is to reach.</param>
    /// <param name="Host">The customer's host.</param>
    public sealed record PlannedProof(string Application, string Host);

    /// <summary>What the step would do: lines in plan order, the hosts and the proofs.</summary>
    /// <param name="Lines">One line per outcome, "no host here" lines included.</param>
    /// <param name="Hosts">The hosts to add.</param>
    /// <param name="Proofs">The pending proofs to issue.</param>
    public sealed record HostPlan(IReadOnlyList<string> Lines, IReadOnlyList<PlannedHost> Hosts, IReadOnlyList<PlannedProof> Proofs);

    /// <summary>Works out the order's addresses, changing nothing.</summary>
    /// <param name="order">The order.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="OnboardingRefusedException">The order asks for something the catalog can't give.</exception>
    public HostPlan Plan(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        NameClaim? claim = NameClaimSteps.OwnedByOrder(_claims, order.OrganizationHandle, order);
        return Plan(order, claim is null ? order.Listing == OnboardingListing.Listed : PreviewListed(order, claim.TenantId));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming) => Preview(order, resuming, new HashSet<string>(StringComparer.Ordinal));

    /// <inheritdoc />
    IReadOnlyList<string> IAppliedStepsPreview.Preview(OnboardingOrder order, bool resuming, IReadOnlySet<string> applied) => Preview(order, resuming, applied);

    private IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming, IReadOnlySet<string> applied)
    {
        ArgumentNullException.ThrowIfNull(order);
        bool answerPending = !applied.Contains(OrganizationStep.StepName);
        NameClaim? claim = NameClaimSteps.OwnedByOrder(_claims, order.OrganizationHandle, order, out bool answered);
        if (!answered)
        {
            throw new OnboardingRefusedException($"The name claims couldn't say who owns {order.OrganizationHandle}; nothing was written. Try again.");
        }
        HostPlan plan = Plan(order, claim is null ? order.Listing == OnboardingListing.Listed : answerPending ? PreviewListed(order, claim.TenantId) : Listed(order, claim.TenantId));
        List<string> lines = new List<string>(plan.Lines);
        foreach (PlannedHost host in plan.Hosts)
        {
            HostData? existing = _hosts.Find(host.Host);
            if (existing is null)
            {
                lines.Add($"Add {host.Host} for {host.Application}.");
            }
            else if (claim is not null && IsOurs(existing, claim.TenantId, host))
            {
                lines.Add($"{host.Host} is already set up for {host.Application}.");
            }
            else
            {
                throw new OnboardingRefusedException($"{host.Host} is already held by another organization.");
            }
        }
        foreach (PlannedProof proof in plan.Proofs)
        {
            lines.Add($"Start a proof for {proof.Host} ({proof.Application}): the customer adds a TXT record _bam-verify.{proof.Host} and points the name at us. It gets no host until the proof succeeds.");
        }
        return lines;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming) => Apply(order, resuming, NoJournal.Instance);

    /// <inheritdoc />
    IReadOnlyList<string> IJournaledStep.Apply(OnboardingOrder order, bool resuming, IOnboardingJournal journal) => Apply(order, resuming, journal);

    private IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming, IOnboardingJournal journal)
    {
        List<string> created = new List<string>();
        NameClaim? claim = NameClaimSteps.OwnedByOrder(_claims, order.OrganizationHandle, order, out bool answered);
        if (!answered)
        {
            throw new OnboardingStepException($"The name claims didn't answer for {order.OrganizationHandle}, so whether this order holds its claim is unknown. Run apply again.", created);
        }
        if (claim is null)
        {
            throw new OnboardingStepException($"This order holds no claim on {order.OrganizationHandle}; the organization step must run first.", created);
        }
        string tenantId = claim.TenantId;
        HostPlan plan = Plan(order, Listed(order, tenantId));
        journal.Intend(OnboardingCreated.TenantPrefix + tenantId);
        created.Add(OnboardingCreated.TenantPrefix + tenantId);
        foreach (PlannedHost host in plan.Hosts)
        {
            HostData? existing = _hosts.Find(host.Host);
            if (existing is not null)
            {
                if (!IsOurs(existing, tenantId, host))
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
            journal.Intend(CreatedPrefix + host.Host);
            try
            {
                _hosts.Add(new HostData
                {
                    Host = host.Host,
                    TenantId = tenantId,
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
        foreach (PlannedProof proof in plan.Proofs)
        {
            if (_proofs.Find(tenantId, proof.Host) is not null)
            {
                if (resuming)
                {
                    created.Add(ProofPrefix + proof.Host);
                }
                continue;
            }
            journal.Intend(ProofPrefix + proof.Host);
            try
            {
                _proofs.Add(new DomainProofData
                {
                    TenantId = tenantId,
                    Host = proof.Host,
                    ApplicationHandle = proof.Application,
                    Level = order.Level.ToString().ToLowerInvariant(),
                    Value = DomainProofData.NewValue(),
                    IssuedUtc = DateTime.UtcNow,
                });
            }
            catch (Exception ex)
            {
                throw new OnboardingStepException($"The proof for {proof.Host} couldn't be issued: {ex.Message}", created, ex);
            }
            created.Add(ProofPrefix + proof.Host);
        }
        return created;
    }

    /// <inheritdoc />
    /// <remarks>Hosts and proofs can be undone whenever the tenant they belong to is known: undo removes only entries that
    /// still belong to it. A claim naming this order with a tenant id the step never recorded refuses.</remarks>
    public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.UndoTenant(_claims, order, created).Refusal;

    /// <inheritdoc />
    UndoTenantChoice IUndoTenant.UndoTenant(OnboardingOrder order, IReadOnlyList<string> created) => NameClaimSteps.UndoTenant(_claims, order, created);

    /// <inheritdoc />
    public void Undo(OnboardingOrder order, IReadOnlyList<string> created)
    {
        UndoTenantChoice tenant = NameClaimSteps.UndoTenant(_claims, order, created);
        if (tenant.Refusal is not null)
        {
            throw new InvalidOperationException($"The hosts can't be removed: {tenant.Refusal}.");
        }
        string? tenantId = tenant.TenantId;
        foreach (string host in OnboardingCreated.Values(created, ProofPrefix).Reverse())
        {
            // Throws when the store refuses; false means the proof was never issued (the step stopped first).
            _proofs.Remove(tenantId ?? string.Empty, host);
        }
        foreach (string host in OnboardingCreated.Values(created, CreatedPrefix).Reverse())
        {
            HostData? existing = _hosts.Find(host);
            if (existing is not null && existing.TenantId == tenantId)
            {
                _hosts.Remove(host);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>A customer's own domain may have a block in front of it once its proof succeeds (bam.sites#345); the
    /// release step removes those, so undo names each one.</remarks>
    public IReadOnlyList<string> UndoNotes(OnboardingOrder order, IReadOnlyList<string> created) =>
        OnboardingCreated.Values(created, ProofPrefix)
            .Select(host => $"{host}: the release step must remove its customer-domain block, if one was added.")
            .ToList();

    // What apply reads: the stored answer, a missing one meaning unlisted; unlisted wins over the order.
    private bool Listed(OnboardingOrder order, string tenantId) =>
        order.Listing == OnboardingListing.Listed && _answers.Read(tenantId) == OnboardingListing.Listed;

    // What preview reads while the organization step hasn't applied: the stored answer once there is one; before that,
    // the order's, which the organization step records before this step writes anything.
    private bool PreviewListed(OnboardingOrder order, string tenantId) =>
        _answers.Find(tenantId) is null ? order.Listing == OnboardingListing.Listed : Listed(order, tenantId);

    private HostPlan Plan(OnboardingOrder order, bool listed)
    {
        CatalogDocument catalog = _catalog.Load();
        HostLabel organization = Label(order.OrganizationHandle);
        IReadOnlyList<string> applications = Applications(order, catalog);
        List<string> lines = new List<string>();
        List<PlannedHost> hosts = new List<PlannedHost>();
        List<PlannedProof> proofs = new List<PlannedProof>();

        foreach (string application in applications)
        {
            ApplicationEntry entry = catalog.Application(application)!;
            string kind = CustomerAddressKinds.Of(entry);
            if (kind == CustomerAddressKinds.Application)
            {
                lines.Add($"No host here for {application}: its application gives {order.OrganizationHandle} its address.");
            }
            else if (kind == CustomerAddressKinds.NamedHost)
            {
                string domain = CustomerHostDomain(catalog, application);
                if (listed)
                {
                    hosts.Add(new PlannedHost(application, Build(organization, domain, order.Level), null));
                }
            }
            else
            {
                lines.Add($"No host here for {application}: its customers use {ProductHost(catalog, application)}.");
            }
        }

        foreach (OnboardingBrand brand in order.Brands ?? Array.Empty<OnboardingBrand>())
        {
            HostLabel label = Label(brand.Handle);
            foreach (string application in brand.Applications ?? Array.Empty<string>())
            {
                ApplicationEntry entry = catalog.Application(application) ?? throw new OnboardingRefusedException($"The brand {brand.Handle} names the application {application}, which the catalog doesn't have.");
                string kind = CustomerAddressKinds.Of(entry);
                if (kind == CustomerAddressKinds.Application)
                {
                    throw new OnboardingRefusedException($"{BrandName(brand)} asks for a host on {application}, whose application gives its customers their addresses.");
                }
                if (kind != CustomerAddressKinds.NamedHost)
                {
                    throw new OnboardingRefusedException($"{BrandName(brand)} asks for a host on {application}, whose customers use {ProductHost(catalog, application)}.");
                }
                string domain = CustomerHostDomain(catalog, application);
                if (listed)
                {
                    hosts.Add(new PlannedHost(application, Build(label, domain, order.Level), brand.Handle));
                }
            }
        }

        foreach (OnboardingCustomerDomain domain in order.CustomerDomains ?? Array.Empty<OnboardingCustomerDomain>())
        {
            proofs.Add(Proof(order, catalog, domain, listed));
        }

        if (!listed)
        {
            lines.Add($"No host carries the name {order.OrganizationHandle} or its brands: the customer is unlisted.");
        }

        List<string> repeated = hosts.Select(host => host.Host).Concat(proofs.Select(proof => proof.Host))
            .GroupBy(host => host, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new OnboardingRefusedException($"The order asks for {string.Join(", ", repeated)} more than once.");
        }
        return new HostPlan(lines, hosts, proofs);
    }

    private static PlannedProof Proof(OnboardingOrder order, CatalogDocument catalog, OnboardingCustomerDomain domain, bool listed)
    {
        string host = (domain.Host ?? string.Empty).Trim().TrimEnd('.');
        if (!listed)
        {
            throw new OnboardingRefusedException($"{host} carries the customer's name, so an unlisted customer can't use it. Record that they agreed to be listed first.");
        }
        if (!HostNames.IsDomain(host))
        {
            throw new OnboardingRefusedException($"{host} isn't a lower-case domain name.");
        }
        DomainEntry? ours = catalog.Domains.FirstOrDefault(entry => entry is not null && (host == entry.Name || host.EndsWith("." + entry.Name, StringComparison.Ordinal)));
        if (ours is not null)
        {
            throw new OnboardingRefusedException($"{host} is under {ours.Name}, one of our own domains, so it can't be a customer's.");
        }
        ApplicationEntry entry = catalog.Application(domain.Application) ?? throw new OnboardingRefusedException($"The customer domain {host} names the application {domain.Application}, which the catalog doesn't have.");
        if (CustomerAddressKinds.Of(entry) == CustomerAddressKinds.Application)
        {
            throw new OnboardingRefusedException($"{host} is for {domain.Application}, whose application takes its customers' own domains through its own form.");
        }
        return new PlannedProof(domain.Application, host);
    }

    private static string BrandName(OnboardingBrand brand) => string.IsNullOrWhiteSpace(brand.Name) ? brand.Handle : brand.Name;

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

    // A named-host application's customers go on its one customer-host domain; the catalog rules require exactly one,
    // so anything else is a broken catalog and refuses the order.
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

    // Where a product-host application's customers go: its own live domain, else a live domain of a product it runs in.
    private static string ProductHost(CatalogDocument catalog, string application)
    {
        List<DomainEntry> live = catalog.Domains.Where(domain => domain is not null && domain.Status == DomainStatuses.Live).ToList();
        DomainEntry? own = live.FirstOrDefault(domain => domain.Application == application);
        if (own is not null)
        {
            return own.Name;
        }
        HashSet<string> products = new HashSet<string>(catalog.Products.Where(product => product is not null && product.Applications.Contains(application, StringComparer.Ordinal)).Select(product => product.Handle), StringComparer.Ordinal);
        DomainEntry? product = live.FirstOrDefault(domain => domain.Product is not null && products.Contains(domain.Product));
        return product?.Name ?? "the product's own host";
    }

    private static bool IsOurs(HostData existing, string tenantId, PlannedHost host) =>
        existing.TenantId == tenantId && existing.ApplicationHandle == host.Application && existing.BrandHandle == host.Brand;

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
            applications.Add(application);
        }
        foreach (string application in applications)
        {
            if (catalog.Application(application) is null)
            {
                throw new OnboardingRefusedException($"The catalog has no application {application}.");
            }
        }
        List<string> distinct = applications.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
        {
            throw new OnboardingRefusedException("The order names no bundle and no applications.");
        }
        return distinct;
    }
}
