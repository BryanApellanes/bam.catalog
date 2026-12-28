using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Test;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The host step against the design's Customer addresses and Listed and unlisted customers (threeheadz-tracker#94,
/// revision 13): <c>customerAddresses</c> decides, "no host here" is a stated outcome, refusals only for what the
/// catalog can't give, the stored listing answer counts, and own domains become pending proofs. Uses the name-claims
/// double (bam.protocol#356 replaces it).
/// </summary>
[UnitTestMenu("Customer address step Should", Selector = "customeraddressstep")]
public class CustomerAddressStepShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = OnboardingStores.Contoso;

    [UnitTest]
    public void SayWhyThereIsNoHostForEachKindOfApplication()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(SayWhyThereIsNoHostForEachKindOfApplication));

        When.A<CustomerAddressStepShould>("plans and applies listed contoso on identity, digital-operations, logger and site-host", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            OnboardingRun run = OnboardingStores.Run(profiles, store, new MemoryNameClaims());
            OnboardingOrder order = Contoso with { Applications = new[] { "identity", "digital-operations", "logger", "site-host" } };
            List<string> plan = run.Plan(order).Steps.Single(step => step.Step == "hosts").Changes.ToList();
            OnboardingResult applied = run.Apply(order, "owner");
            return new NoHostOutcome(plan, applied, store.RetrieveAll<HostData>().Select(host => host.Host).ToList());
        })
        .TheTest
        .ShouldPass<NoHostOutcome>((because, outcome) =>
        {
            because.ItsTrue($"each kind gets its line, none a refusal ({string.Join(" | ", outcome.Plan)})", outcome.Plan.SequenceEqual(new[]
            {
                "No host here for digital-operations: its application gives contoso its address.",
                "No host here for logger: its customers use lumberjack.live.",
                "No host here for site-host: its customers use the product's own host.",
                "Add contoso.dev.whoiam.is for identity.",
            }));
            because.ItsTrue($"the apply finishes with the one named host ({string.Join(",", outcome.Hosts)})", outcome.Applied.Finished && outcome.Hosts.SequenceEqual(new[] { "contoso.dev.whoiam.is" }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void GiveAnUnlistedCustomerNoHostCarryingItsName()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(GiveAnUnlistedCustomerNoHostCarryingItsName));

        When.A<CustomerAddressStepShould>("onboards fabrikam unlisted on Essential, then on identity with a brand", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            OnboardingRun run = OnboardingStores.Run(profiles, store, new MemoryNameClaims());
            OnboardingOrder essential = new OnboardingOrder { Listing = OnboardingListing.Unlisted, OrganizationHandle = "fabrikam", Name = "Fabrikam", BundleHandle = "essential" };
            List<string> essentialPlan = run.Plan(essential).Steps.Single(step => step.Step == "hosts").Changes.ToList();
            OnboardingOrder identity = essential with { OrganizationHandle = "fabrikam2", BundleHandle = null, Applications = new[] { "identity" }, Brands = new[] { new OnboardingBrand { Handle = "fabbrand", Name = "Fab", Applications = new[] { "identity" } } } };
            OnboardingResult applied = run.Apply(identity, "owner");
            return new UnlistedOutcome(essentialPlan, applied, store.RetrieveAll<HostData>().Count());
        })
        .TheTest
        .ShouldPass<UnlistedOutcome>((because, outcome) =>
        {
            because.ItsTrue($"demo 3's plan: the platform gives the address, and no host carries the name ({string.Join(" | ", outcome.EssentialPlan)})", outcome.EssentialPlan.SequenceEqual(new[]
            {
                "No host here for digital-operations: its application gives fabrikam its address.",
                "No host carries the name fabrikam or its brands: the customer is unlisted.",
            }));
            because.ItsTrue("on a named-host application the unlisted order still applies, as a stated outcome", outcome.Applied.Finished);
            because.ItsTrue($"with no host for the organization or its brand ({outcome.Hosts})", outcome.Hosts == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseABrandHostTheCatalogCantGive()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseABrandHostTheCatalogCantGive));

        When.A<CustomerAddressStepShould>("plans contoso with Fourth Coffee asking for a host on logger, on digital-operations, and on an unknown application", () => this, _ =>
        {
            OnboardingRun run = OnboardingStores.Run(new ProfileManager(new EncryptedProfileRepository(store)), store, new MemoryNameClaims());
            string logger = OnboardingStores.Catch(() => run.Plan(Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "logger" } } } }));
            string platform = OnboardingStores.Catch(() => run.Plan(Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "digital-operations" } } } }));
            string unknown = OnboardingStores.Catch(() => run.Plan(Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "nothing" } } } }));
            string unlistedLogger = OnboardingStores.Catch(() => run.Plan(Contoso with { Listing = OnboardingListing.Unlisted, Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "logger" } } } }));
            string badHandle = OnboardingStores.Catch(() => run.Plan(Contoso with { Brands = new[] { new OnboardingBrand { Handle = "North_Wind", Name = "x" } } }));
            return new BrandRefusalOutcome(logger, platform, unknown, unlistedLogger, badHandle);
        })
        .TheTest
        .ShouldPass<BrandRefusalOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a host on a product-host application is refused in the design's words ({outcome.Logger})", outcome.Logger == "OnboardingRefusedException: Fourth Coffee asks for a host on logger, whose customers use lumberjack.live.");
            because.ItsTrue($"so is one on an application application ({outcome.Platform})", outcome.Platform == "OnboardingRefusedException: Fourth Coffee asks for a host on digital-operations, whose application gives its customers their addresses.");
            because.ItsTrue($"and on an unknown application ({outcome.Unknown})", outcome.Unknown == "OnboardingRefusedException: The brand fourthcoffee names the application nothing, which the catalog doesn't have.");
            because.ItsTrue($"the catalog can't give it whether listed or not ({outcome.UnlistedLogger})", outcome.UnlistedLogger == outcome.Logger);
            because.ItsTrue($"a brand handle that isn't a host label is refused ({outcome.BadHandle})", outcome.BadHandle == "OnboardingRefusedException: The handle 'North_Wind' can't be part of a host name.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAnOwnDomainOnAnUnlistedOrder()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseAnOwnDomainOnAnUnlistedOrder));

        When.A<CustomerAddressStepShould>("plans and applies unlisted contoso naming contoso.com", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            OnboardingOrder order = Contoso with { Listing = OnboardingListing.Unlisted, Applications = new[] { "site-host" }, CustomerDomains = new[] { new OnboardingCustomerDomain("contoso.com", "site-host") } };
            string plan = OnboardingStores.Catch(() => run.Plan(order));
            string apply = OnboardingStores.Catch(() => run.Apply(order, "owner"));
            return new UnlistedDomainOutcome(plan, apply, profiles.FindOrganizationByHandle("contoso") is null && claims.Writes == 0 && store.RetrieveAll<DomainProofData>().Count() == 0);
        })
        .TheTest
        .ShouldPass<UnlistedDomainOutcome>((because, outcome) =>
        {
            const string Refusal = "OnboardingRefusedException: contoso.com carries the customer's name, so an unlisted customer can't use it. Record that they agreed to be listed first.";
            because.ItsTrue($"the plan refuses in the design's words ({outcome.Plan})", outcome.Plan == Refusal);
            because.ItsTrue($"so does the apply ({outcome.Apply})", outcome.Apply == Refusal);
            because.ItsTrue("before anything was written", outcome.NothingWritten);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MakeAnOwnDomainAPendingProofNeverAHost()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(MakeAnOwnDomainAPendingProofNeverAHost));

        When.A<CustomerAddressStepShould>("onboards contoso on site-host with www.contoso.com while another tenant has a pending proof for it, then undoes", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            RepositoryDomainProofs proofs = new RepositoryDomainProofs(store);
            proofs.Add(new DomainProofData { TenantId = "t-mallory", Host = "www.contoso.com", ApplicationHandle = "site-host", Level = "dev", Value = DomainProofData.NewValue(), IssuedUtc = DateTime.UtcNow });
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            OnboardingOrder order = Contoso with { Applications = new[] { "site-host" }, CustomerDomains = new[] { new OnboardingCustomerDomain("www.contoso.com", "site-host") } };
            List<string> plan = run.Plan(order).Steps.Single(step => step.Step == "hosts").Changes.ToList();
            OnboardingResult applied = run.Apply(order, "owner");
            string tenant = claims.Peek("contoso")!.TenantId;
            DomainProofData? ours = proofs.Find(tenant, "www.contoso.com");
            int proofsForHost = proofs.ForHost("www.contoso.com").Count;
            int hostRows = store.RetrieveAll<HostData>().Count();
            run.Undo(order.Key, "owner");
            return new ProofOutcome(plan, applied, ours, proofsForHost, hostRows, proofs.Find(tenant, "www.contoso.com") is null, proofs.Find("t-mallory", "www.contoso.com") is not null);
        })
        .TheTest
        .ShouldPass<ProofOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan says a proof starts and no host until it succeeds ({string.Join(" | ", outcome.Plan)})", outcome.Plan.Contains("Start a proof for www.contoso.com (site-host): the customer adds a TXT record _bam-verify.www.contoso.com and points the name at us. It gets no host until the proof succeeds."));
            because.ItsTrue($"the apply finishes despite another tenant's pending proof ({outcome.Applied.Failure ?? "finished"})", outcome.Applied.Finished);
            because.ItsTrue("the proof is the tenant's, with a random value and an issue time", outcome.Ours is not null && outcome.Ours.Value.Length == 64 && outcome.Ours.ApplicationHandle == "site-host" && outcome.Ours.Level == "dev" && outcome.Ours.IssuedUtc > DateTime.UtcNow.AddMinutes(-5));
            because.ItsTrue($"both proofs stand side by side ({outcome.ProofsForHost})", outcome.ProofsForHost == 2);
            because.ItsTrue($"and no host row was made ({outcome.HostRows})", outcome.HostRows == 0);
            because.ItsTrue("undo removed only this tenant's proof", outcome.OursGone && outcome.OthersKept);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseOwnDomainsTheCatalogCantGive()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseOwnDomainsTheCatalogCantGive));

        When.A<CustomerAddressStepShould>("plans own domains on the platform, under one of our domains, and badly written", () => this, _ =>
        {
            OnboardingRun run = OnboardingStores.Run(new ProfileManager(new EncryptedProfileRepository(store)), store, new MemoryNameClaims());
            string platform = OnboardingStores.Catch(() => run.Plan(Contoso with { CustomerDomains = new[] { new OnboardingCustomerDomain("www.contoso.com", "digital-operations") } }));
            string ours = OnboardingStores.Catch(() => run.Plan(Contoso with { CustomerDomains = new[] { new OnboardingCustomerDomain("contoso.whoiam.is", "identity") } }));
            string bad = OnboardingStores.Catch(() => run.Plan(Contoso with { CustomerDomains = new[] { new OnboardingCustomerDomain("WWW.Contoso.com", "identity") } }));
            string named = OnboardingStores.Catch(() => run.Plan(Contoso with { CustomerDomains = new[] { new OnboardingCustomerDomain("id.contoso.com", "identity") } }));
            return new OwnDomainOutcome(platform, ours, bad, named);
        })
        .TheTest
        .ShouldPass<OwnDomainOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the platform takes own domains through its own form ({outcome.Platform})", outcome.Platform == "OnboardingRefusedException: www.contoso.com is for digital-operations, whose application takes its customers' own domains through its own form.");
            because.ItsTrue($"a name under one of our domains can't be a customer's ({outcome.Ours})", outcome.Ours == "OnboardingRefusedException: contoso.whoiam.is is under whoiam.is, one of our own domains, so it can't be a customer's.");
            because.ItsTrue($"a domain that isn't lower case is refused ({outcome.Bad})", outcome.Bad == "OnboardingRefusedException: WWW.Contoso.com isn't a lower-case domain name.");
            because.ItsTrue($"a named-host application may take an own domain as an upgrade ({outcome.Named})", outcome.Named == "no exception");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void PreviewFromTheOrderUntilTheOrganizationStepAppliesButApplyFromTheStoredAnswer()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(PreviewFromTheOrderUntilTheOrganizationStepAppliesButApplyFromTheStoredAnswer));

        When.A<CustomerAddressStepShould>("previews listed contoso's hosts when its claim exists but no answer was stored, before and after the organization step applied, applies, then previews with an answer stored", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.Put(new NameClaim("contoso", NameKind.Organization, "t-contoso", Contoso.Key, NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            RepositoryListingAnswers answers = new RepositoryListingAnswers(store);
            HostStep step = new HostStep(new FixedCatalogSource(), new RepositoryHostStore(store, answers), new HostNames(), claims, answers, new RepositoryDomainProofs(store));
            OnboardingOrder withDomain = Contoso with { CustomerDomains = new[] { new OnboardingCustomerDomain("contoso.com", "identity") } };
            // An apply that stopped between the claim and the answer: the organization step records the answer before
            // this step writes anything, so preview reads the order's.
            List<string> missingPreview = step.Preview(Contoso, false).ToList();
            string missingDomainPreview = OnboardingStores.Catch(() => step.Preview(withDomain, false));
            // Once the organization step applied, a missing answer means unlisted in preview too, so plan and apply agree.
            IAppliedStepsPreview afterOrganization = step;
            HashSet<string> organizationApplied = new HashSet<string>(StringComparer.Ordinal) { OrganizationStep.StepName };
            List<string> appliedPreview = afterOrganization.Preview(Contoso, false, organizationApplied).ToList();
            string appliedDomainPreview = OnboardingStores.Catch(() => afterOrganization.Preview(withDomain, false, organizationApplied));
            // Apply reads only the stored answer: a missing one means unlisted.
            step.Apply(Contoso, false);
            int hostsAfterApply = store.RetrieveAll<HostData>().Count();
            string missingDomainApply = OnboardingStores.Catch(() => step.Apply(withDomain, false));
            int proofsAfterApply = store.RetrieveAll<DomainProofData>().Count();
            answers.Record(new ListingAnswerData { TenantId = "t-contoso", Answer = nameof(OnboardingListing.Listed), RecordedBy = "owner", RecordedUtc = DateTime.UtcNow, Reference = "email" });
            List<string> stored = step.Preview(Contoso, false).ToList();
            List<string> unlistedOrder = step.Preview(Contoso with { Listing = OnboardingListing.Unlisted }, false).ToList();
            return new MissingAnswerOutcome(answers.Read("t-contoso"), answers.Read("t-nobody"), missingPreview, missingDomainPreview, appliedPreview, appliedDomainPreview, hostsAfterApply, missingDomainApply, proofsAfterApply, stored, unlistedOrder);
        })
        .TheTest
        .ShouldPass<MissingAnswerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a missing answer reads as unlisted, a stored one as itself ({outcome.Missing}, {outcome.Stored})", outcome.Missing == OnboardingListing.Unlisted && outcome.Stored == OnboardingListing.Listed);
            because.ItsTrue($"with no answer stored, preview uses the order's, so the host is planned ({string.Join(" | ", outcome.MissingPreview)})", outcome.MissingPreview.SequenceEqual(new[] { "Add contoso.dev.whoiam.is for identity." }));
            because.ItsTrue($"and its own domain previews ({outcome.MissingDomainPreview})", outcome.MissingDomainPreview == "no exception");
            because.ItsTrue($"once the organization step applied, preview reads the missing answer as unlisted ({string.Join(" | ", outcome.AppliedPreview)})", outcome.AppliedPreview.SequenceEqual(new[] { "No host carries the name contoso or its brands: the customer is unlisted." }));
            because.ItsTrue($"and refuses the own domain, as apply would ({outcome.AppliedDomainPreview})", outcome.AppliedDomainPreview.StartsWith("OnboardingRefusedException: contoso.com carries the customer's name", StringComparison.Ordinal));
            because.ItsTrue($"but apply reads the missing answer as unlisted: no named host ({outcome.HostsAfterApply})", outcome.HostsAfterApply == 0);
            because.ItsTrue($"and its own domain is refused ({outcome.MissingDomainApply}), with no proof issued ({outcome.ProofsAfterApply})", outcome.MissingDomainApply.StartsWith("OnboardingRefusedException: contoso.com carries the customer's name", StringComparison.Ordinal) && outcome.ProofsAfterApply == 0);
            because.ItsTrue($"with the answer stored, the host is planned ({string.Join(" | ", outcome.StoredPlan)})", outcome.StoredPlan.SequenceEqual(new[] { "Add contoso.dev.whoiam.is for identity." }));
            because.ItsTrue($"and unlisted wins when the order and the stored answer disagree ({string.Join(" | ", outcome.UnlistedOrderPlan)})", outcome.UnlistedOrderPlan.SequenceEqual(new[] { "No host carries the name contoso or its brands: the customer is unlisted." }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record NoHostOutcome(List<string> Plan, OnboardingResult Applied, List<string> Hosts);

    private sealed record UnlistedOutcome(List<string> EssentialPlan, OnboardingResult Applied, int Hosts);

    private sealed record BrandRefusalOutcome(string Logger, string Platform, string Unknown, string UnlistedLogger, string BadHandle);

    private sealed record UnlistedDomainOutcome(string Plan, string Apply, bool NothingWritten);

    private sealed record ProofOutcome(List<string> Plan, OnboardingResult Applied, DomainProofData? Ours, int ProofsForHost, int HostRows, bool OursGone, bool OthersKept);

    private sealed record OwnDomainOutcome(string Platform, string Ours, string Bad, string Named);

    private sealed record MissingAnswerOutcome(OnboardingListing Stored, OnboardingListing Missing, List<string> MissingPreview, string MissingDomainPreview, List<string> AppliedPreview, string AppliedDomainPreview, int HostsAfterApply, string MissingDomainApply, int ProofsAfterApply, List<string> StoredPlan, List<string> UnlistedOrderPlan);
}
