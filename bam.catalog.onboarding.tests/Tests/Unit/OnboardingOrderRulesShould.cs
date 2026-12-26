using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The order rules from the onboarding design's revision 9 (threeheadz-tracker#94): listing is required, a changed
/// order is refused, every entry names its actor, undo asks every step first, an unlisted customer gets no named host,
/// brands get hosts, and a resumed run never adopts an organization it can't prove it made.
/// </summary>
[UnitTestMenu("Onboarding order rules Should", Selector = "onboardrules")]
public class OnboardingOrderRulesShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = new OnboardingOrder { Listing = OnboardingListing.Listed, OrganizationHandle = "contoso", Name = "Contoso", Applications = new[] { "identity" } };

    [UnitTest]
    public void RefuseAnOrderWithoutListingOrThatChanged()
    {
        When.A<OnboardingOrderRulesShould>("plans an order with no listing, applies contoso as alice, then applies and undoes a changed contoso", () => this, _ =>
        {
            List<string> calls = new List<string>();
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(new[] { new RecordingStep("one", calls), new RecordingStep("two", calls) }, ledger);
            string noListing = OnboardingStores.Catch(() => run.Plan(Contoso with { Listing = null }));
            run.Apply(Contoso, "alice");
            int writes = ledger.Writes;
            string changed = OnboardingStores.Catch(() => run.Apply(Contoso with { Name = "Contoso Ltd" }, "alice"));
            string changedUndo = OnboardingStores.Catch(() => run.Undo(Contoso with { Applications = new[] { "identity", "logger" } }, "alice"));
            string sameAgain = OnboardingStores.Catch(() => run.Apply(Contoso, "alice"));
            List<string> actors = ledger.Find(Contoso.Key).Select(record => record.Actor + ":" + (record.ContentHash == Contoso.ContentHash)).ToList();
            return new ChangedOutcome(noListing, changed, changedUndo, sameAgain, ledger.Writes - writes, actors);
        })
        .TheTest
        .ShouldPass<ChangedOutcome>((because, outcome) =>
        {
            because.ItsTrue($"an order with no listing is refused ({outcome.NoListing})", outcome.NoListing.StartsWith("OnboardingRefusedException: The order must say listed or unlisted", StringComparison.Ordinal));
            because.ItsTrue($"a changed order is refused ({outcome.Changed})", outcome.Changed == "OnboardingRefusedException: The order contoso@dev changed since it was applied. Use the change commands for an existing customer.");
            because.ItsTrue($"undo refuses a changed order too ({outcome.ChangedUndo})", outcome.ChangedUndo.Contains("changed since it was applied", StringComparison.Ordinal));
            because.ItsTrue($"the same order again is fine ({outcome.SameAgain})", outcome.SameAgain == "no exception");
            because.ItsTrue($"and nothing was written by the refusals ({outcome.WritesAfter})", outcome.WritesAfter == 0);
            because.ItsTrue($"every entry names alice and the order's contents ({string.Join(",", outcome.Actors)})", outcome.Actors.Count == 2 && outcome.Actors.All(actor => actor == "alice:True"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AskEveryStepBeforeUndoingAny()
    {
        When.A<OnboardingOrderRulesShould>("applies three steps, then undoes while the first says the customer is live", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = new List<RecordingStep> { new RecordingStep("one", calls), new RecordingStep("two", calls), new RecordingStep("three", calls) };
            OnboardingRun run = new OnboardingRun(steps, new MemoryOnboardingLedger());
            run.Apply(Contoso, "owner");
            steps[0].RefuseUndo = "contoso has people";
            calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(Contoso, "owner"));
            List<string> refusedCalls = calls.ToList();
            steps[0].RefuseUndo = null;
            OnboardingResult undone = run.Undo(Contoso, "owner");
            return new UndoGateOutcome(refused, refusedCalls, undone);
        })
        .TheTest
        .ShouldPass<UndoGateOutcome>((because, outcome) =>
        {
            because.ItsTrue($"one step's no stops the undo, naming why ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. one: contoso has people");
            because.ItsTrue($"every step was asked and none undone ({string.Join(", ", outcome.RefusedCalls)})", outcome.RefusedCalls.SequenceEqual(new[] { "can-undo three", "can-undo two", "can-undo one" }));
            because.ItsTrue("once it says yes, the undo runs", outcome.Undone.Finished && outcome.Undone.Done.Count == 3);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void GiveAnUnlistedCustomerNoNamedHostAndBrandsTheirOwn()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(GiveAnUnlistedCustomerNoNamedHostAndBrandsTheirOwn));

        When.A<OnboardingOrderRulesShould>("onboards fabrikam unlisted, then contoso listed with the brand seattlesbest on identity", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            OnboardingRun run = Run(profiles, store);
            OnboardingOrder fabrikam = new OnboardingOrder { Listing = OnboardingListing.Unlisted, OrganizationHandle = "fabrikam", Name = "Fabrikam", Applications = new[] { "identity" } };
            List<string> unlistedPlan = run.Plan(fabrikam).Steps.SelectMany(step => step.Changes).ToList();
            run.Apply(fabrikam, "owner");
            int hostsAfterUnlisted = store.RetrieveAll<HostData>().Count();

            OnboardingOrder contoso = Contoso with { Brands = new[] { new OnboardingBrand { Handle = "seattlesbest", Name = "Seattle's Best", Applications = new[] { "identity" } } } };
            List<string> listedPlan = run.Plan(contoso).Steps.SelectMany(step => step.Changes).ToList();
            run.Apply(contoso, "owner");
            List<string> hosts = store.RetrieveAll<HostData>().OrderBy(host => host.Host, StringComparer.Ordinal).Select(host => $"{host.Host}>{host.Kind}>{host.BrandHandle}").ToList();
            string badBrand = OnboardingStores.Catch(() => run.Plan(Contoso with { OrganizationHandle = "northwind", Brands = new[] { new OnboardingBrand { Handle = "North_Wind", Name = "x" } } }));
            return new HostsOutcome(unlistedPlan, hostsAfterUnlisted, listedPlan, hosts, badBrand);
        })
        .TheTest
        .ShouldPass<HostsOutcome>((because, outcome) =>
        {
            because.ItsTrue($"an unlisted plan says no host carries the name ({string.Join(" | ", outcome.UnlistedPlan)})", outcome.UnlistedPlan.Contains("No host carries the name fabrikam or its brands: the customer is unlisted."));
            because.ItsTrue($"and none is made ({outcome.HostsAfterUnlisted})", outcome.HostsAfterUnlisted == 0);
            because.ItsTrue($"a listed brand gets its host ({string.Join(" | ", outcome.ListedPlan)})", outcome.ListedPlan.Contains("Add seattlesbest.dev.whoiam.is for identity."));
            because.ItsTrue($"saved as a brand host ({string.Join(" ", outcome.Hosts)})", outcome.Hosts.SequenceEqual(new[] { "contoso.dev.whoiam.is>Organization>", "seattlesbest.dev.whoiam.is>Brand>seattlesbest" }));
            because.ItsTrue($"a brand handle that isn't a host label is refused ({outcome.BadBrand})", outcome.BadBrand == "OnboardingRefusedException: The handle 'North_Wind' can't be part of a host name.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NeverAdoptAnOrganizationItCantProveItMade()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(NeverAdoptAnOrganizationItCantProveItMade));

        When.A<OnboardingOrderRulesShould>("resumes contoso after someone else registered contoso with the same name", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(store);
            OnboardingRun run = Run(profiles, store);
            // The earlier attempt recorded Started and stopped before it registered anything.
            ledger.Record(new OnboardingStepRecord(Contoso.Key, "organization", OnboardingStepStatus.Started, Array.Empty<string>(), null, "owner", Contoso.ContentHash));
            profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = "contoso", Name = "Contoso" });
            string resumed = OnboardingStores.Catch(() => run.Apply(Contoso, "owner"));
            return new AdoptOutcome(resumed, store.RetrieveAll<HostData>().Count());
        })
        .TheTest
        .ShouldPass<AdoptOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the run refuses rather than adopt it ({outcome.Resumed})", outcome.Resumed == "OnboardingRefusedException: The organization contoso exists, and nothing proves this order made it. Check it by hand before resuming.");
            because.ItsTrue("and adds no host for it", outcome.Hosts == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindCustomerHostMistakesInTheCatalog()
    {
        When.A<OnboardingOrderRulesShould>("checks domains that take customer hosts with no application, twice for one, and parked", () => this, _ =>
        {
            CatalogDocument document = new FixedCatalogSource().Load();
            CatalogDocument broken = new CatalogDocument
            {
                Applications = document.Applications,
                Products = document.Products,
                Skus = document.Skus,
                Bundles = document.Bundles,
                Domains = document.Domains.Concat(new[]
                {
                    new DomainEntry { Name = "noapp.test", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", CustomerHosts = true },
                    new DomainEntry { Name = "second.test", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "live", Application = "identity", CustomerHosts = true },
                    new DomainEntry { Name = "parked.test", Roles = new List<string> { DomainRoles.Application }, MainRole = DomainRoles.Application, Status = "parked", Application = "logger", CustomerHosts = true },
                }).ToList(),
            };
            return new CatalogRules().Check(broken).Select(finding => finding.ToString()).ToList();
        })
        .TheTest
        .ShouldPass<List<string>>((because, findings) =>
        {
            because.ItsTrue($"no application ({string.Join(" | ", findings)})", findings.Contains("domain noapp.test: It takes customer hosts but names no application."));
            because.ItsTrue("two for identity", findings.Contains("domain second.test: It takes customer hosts for identity, and so does whoiam.is; only one domain may."));
            because.ItsTrue("parked", findings.Contains("domain parked.test: It takes customer hosts but is parked, not live."));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static OnboardingRun Run(IProfileManager profiles, ObjectDataRepository store)
    {
        FixedCatalogSource catalog = new FixedCatalogSource();
        return new OnboardingRun(
            new IOnboardingStep[]
            {
                new OrganizationStep(profiles, catalog, new CatalogRules()),
                new HostStep(catalog, new RepositoryHostStore(store), new HostNames()),
            },
            new RepositoryOnboardingLedger(store));
    }

    private sealed record ChangedOutcome(string NoListing, string Changed, string ChangedUndo, string SameAgain, int WritesAfter, List<string> Actors);

    private sealed record UndoGateOutcome(string Refused, List<string> RefusedCalls, OnboardingResult Undone);

    private sealed record HostsOutcome(List<string> UnlistedPlan, int HostsAfterUnlisted, List<string> ListedPlan, List<string> Hosts, string BadBrand);

    private sealed record AdoptOutcome(string Resumed, int Hosts);
}
