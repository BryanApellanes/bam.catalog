using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

[UnitTestMenu("Onboarding steps Should", Selector = "onboardsteps")]
public class OnboardingStepsShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RefuseUnsafeReservedOrTakenHandlesBeforeWriting()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseUnsafeReservedOrTakenHandlesBeforeWriting));

        When.A<OnboardingStepsShould>("tries handles that aren't host labels, are reserved, or are taken (bamtk#518)", () => this, _ =>
        {
            EncryptedProfileRepository repository = new EncryptedProfileRepository(store);
            ProfileManager profiles = new ProfileManager(repository);
            profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = "fabrikam", Name = "Fabrikam" });
            OnboardingRun run = Run(profiles, store);
            Dictionary<string, string> refusals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string handle in new[] { "Contoso", "con_toso", "-contoso", "xn--contoso", "www", "id", "logger", "retail", "fabrikam" })
            {
                refusals[handle] = OnboardingStores.Catch(() => run.Apply(new OnboardingOrder { OrganizationHandle = handle, Name = "Someone", Applications = new[] { "identity" } }));
            }
            string noName = OnboardingStores.Catch(() => run.Apply(new OnboardingOrder { OrganizationHandle = "contoso", Name = " ", Applications = new[] { "identity" } }));
            bool nothingWritten = profiles.FindOrganizationByHandle("contoso") is null
                && new[] { "Contoso", "www", "id", "logger", "retail" }.All(handle => profiles.FindOrganizationByHandle(handle) is null)
                && store.RetrieveAll<HostData>().Count() == 0
                && store.RetrieveAll<OnboardingStepData>().Count() == 0;
            return new RefusalsOutcome(refusals, noName, nothingWritten, profiles.FindOrganizationByHandle("fabrikam")?.Name);
        })
        .TheTest
        .ShouldPass<RefusalsOutcome>((because, outcome) =>
        {
            foreach (string handle in new[] { "Contoso", "con_toso", "-contoso", "xn--contoso" })
            {
                because.ItsTrue($"{handle} isn't a host label ({outcome.Refusals[handle]})", outcome.Refusals[handle].StartsWith("OnboardingRefusedException: The handle '" + handle + "' can't be part of a host name", StringComparison.Ordinal));
            }
            foreach (string handle in new[] { "www", "id", "logger", "retail" })
            {
                because.ItsTrue($"{handle} is reserved ({outcome.Refusals[handle]})", outcome.Refusals[handle] == $"OnboardingRefusedException: The handle {handle} is reserved for our own names.");
            }
            because.ItsTrue($"a handle another organization holds is refused ({outcome.Refusals["fabrikam"]})", outcome.Refusals["fabrikam"] == "OnboardingRefusedException: The handle fabrikam is already taken by another organization.");
            because.ItsTrue($"so is an order with no name ({outcome.NoName})", outcome.NoName == "OnboardingRefusedException: The order has no organization name.");
            because.ItsTrue("nothing was written: no organization, host or ledger row", outcome.NothingWritten);
            because.ItsTrue($"and fabrikam is untouched ({outcome.FabrikamName})", outcome.FabrikamName == "Fabrikam");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SetUpACustomerOnceAndUndoIt()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(SetUpACustomerOnceAndUndoIt));

        When.A<OnboardingStepsShould>("onboards contoso on the both bundle at dev, applies again, then undoes", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            OnboardingRun run = Run(profiles, store);
            OnboardingOrder order = new OnboardingOrder { OrganizationHandle = "contoso", Name = "Contoso", BundleHandle = "both" };
            OnboardingPlan plan = run.Plan(order);
            bool plannedNothingWritten = profiles.FindOrganizationByHandle("contoso") is null && store.RetrieveAll<HostData>().Count() == 0;
            OnboardingResult first = run.Apply(order);
            List<string> hosts = store.RetrieveAll<HostData>().Select(host => $"{host.Host}>{host.ApplicationHandle}>{host.Verified}").OrderBy(host => host, StringComparer.Ordinal).ToList();
            OnboardingResult second = run.Apply(order);
            int hostRows = store.RetrieveAll<HostData>().Count();
            OnboardingResult undo = run.Undo(order);
            return new LifecycleOutcome(
                plan.Steps.SelectMany(step => step.Changes).ToList(),
                plannedNothingWritten,
                first,
                hosts,
                second,
                hostRows,
                undo,
                profiles.FindOrganizationByHandle("contoso") is null,
                store.RetrieveAll<HostData>().Count());
        })
        .TheTest
        .ShouldPass<LifecycleOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan names the organization and both hosts ({string.Join(" | ", outcome.Plan)})", outcome.Plan.SequenceEqual(new[]
            {
                "Register the organization contoso (Contoso).",
                "Add contoso.dev.threeheadz.com for digital-operations.",
                "Add contoso.dev.whoiam.is for identity.",
            }));
            because.ItsTrue("and writes nothing", outcome.PlannedNothingWritten);
            because.ItsTrue($"apply ran both steps ({outcome.First})", outcome.First.Finished && outcome.First.Done.SequenceEqual(new[] { "organization", "hosts" }));
            because.ItsTrue($"each application got its host, verified because it's on our domain ({string.Join(" ", outcome.Hosts)})", outcome.Hosts.SequenceEqual(new[] { "contoso.dev.threeheadz.com>digital-operations>True", "contoso.dev.whoiam.is>identity>True" }));
            because.ItsTrue($"a second apply changes nothing ({outcome.Second})", outcome.Second.Finished && outcome.Second.Done.Count == 0 && outcome.HostRowsAfterSecond == 2);
            because.ItsTrue($"undo took back the hosts, then the organization ({string.Join(",", outcome.Undo.Done)})", outcome.Undo.Finished && outcome.Undo.Done.SequenceEqual(new[] { "hosts", "organization" }));
            because.ItsTrue("so neither is left", outcome.OrganizationGone && outcome.HostRowsAfterUndo == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveWhatTheRunDidntMake()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(LeaveWhatTheRunDidntMake));

        When.A<OnboardingStepsShould>("undoes contoso after alice joined it, and after its host was handed to another organization", () => this, _ =>
        {
            EncryptedProfileRepository repository = new EncryptedProfileRepository(store);
            ProfileManager profiles = new ProfileManager(repository);
            OnboardingRun run = Run(profiles, store);
            OnboardingOrder order = new OnboardingOrder { OrganizationHandle = "contoso", Name = "Contoso", Applications = new[] { "identity" } };
            run.Apply(order);

            repository.SavePerson(new Bam.Protocol.Data.Profile.PersonData { Handle = "alice", FirstName = "alice" });
            repository.AddPersonToGroup("alice", EncryptedProfileRepository.TenantGroupPrefix("contoso") + "members");
            OnboardingResult refused = run.Undo(order);
            bool organizationKept = profiles.FindOrganizationByHandle("contoso") is not null;

            RepositoryHostStore hosts = new RepositoryHostStore(store);
            OnboardingOrder northwind = new OnboardingOrder { OrganizationHandle = "northwind", Name = "Northwind", Applications = new[] { "identity" } };
            run.Apply(northwind);
            HostData moved = ((IHostStore)hosts).Find("northwind.dev.whoiam.is")!;
            moved.OrganizationHandle = "fabrikam";
            store.Update(moved);
            run.Undo(northwind);
            return new LeaveOutcome(refused, organizationKept, ((IHostStore)hosts).Find("northwind.dev.whoiam.is")?.OrganizationHandle);
        })
        .TheTest
        .ShouldPass<LeaveOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the host went first, then the undo stopped at the organization ({outcome.Refused})",
                outcome.Refused.Done.SequenceEqual(new[] { "hosts" }) && outcome.Refused.FailedStep == "organization" && outcome.Refused.Failure!.Contains("1 person in its groups", StringComparison.Ordinal));
            because.ItsTrue("and the organization holding alice is still there", outcome.OrganizationKept);
            because.ItsTrue($"a host the run recorded but that now belongs to someone else stays ({outcome.MovedHostOwner})", outcome.MovedHostOwner == "fabrikam");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAHostAnotherOrganizationHolds()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseAHostAnotherOrganizationHolds));

        When.A<OnboardingStepsShould>("applies two orders that want the same host, and orders the catalog can't place", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            RepositoryHostStore hosts = new RepositoryHostStore(store);
            OnboardingRun run = Run(profiles, store);
            hosts.Add(new HostData { Host = "Contoso.Dev.WhoIAm.is.", OrganizationHandle = "contoso-brand-owner", ApplicationHandle = "identity", Level = "dev", Verified = true });
            string taken = OnboardingStores.Catch(() => run.Apply(new OnboardingOrder { OrganizationHandle = "contoso", Name = "Contoso", Applications = new[] { "identity" } }));
            string direct = OnboardingStores.Catch(() => hosts.Add(new HostData { Host = "contoso.dev.whoiam.is", OrganizationHandle = "contoso" }));
            string unknownBundle = OnboardingStores.Catch(() => run.Plan(new OnboardingOrder { OrganizationHandle = "acme", Name = "Acme", BundleHandle = "platinum" }));
            string noDomain = OnboardingStores.Catch(() => run.Plan(new OnboardingOrder { OrganizationHandle = "acme", Name = "Acme", Applications = new[] { "logger" } }));
            string twoDomains = OnboardingStores.Catch(() => run.Plan(new OnboardingOrder { OrganizationHandle = "acme", Name = "Acme", Applications = new[] { "twice" } }));
            string unknownApplication = OnboardingStores.Catch(() => run.Plan(new OnboardingOrder { OrganizationHandle = "acme", Name = "Acme", Applications = new[] { "nothing" } }));
            string empty = OnboardingStores.Catch(() => run.Plan(new OnboardingOrder { OrganizationHandle = "acme", Name = "Acme" }));
            return new TakenOutcome(taken, direct, profiles.FindOrganizationByHandle("contoso") is null, unknownBundle, noDomain, twoDomains, unknownApplication, empty);
        })
        .TheTest
        .ShouldPass<TakenOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a host held by another organization refuses the order, matching in any case ({outcome.Taken})", outcome.Taken == "OnboardingRefusedException: contoso.dev.whoiam.is is already held by another organization.");
            because.ItsTrue("before the organization was registered", outcome.NoOrganization);
            because.ItsTrue($"the store refuses a second entry for the name ({outcome.Direct})", outcome.Direct == "InvalidOperationException: contoso.dev.whoiam.is is already held.");
            because.ItsTrue($"an unknown bundle is refused ({outcome.UnknownBundle})", outcome.UnknownBundle == "OnboardingRefusedException: The catalog has no bundle platinum.");
            because.ItsTrue($"so is an application with no domain ({outcome.NoDomain})", outcome.NoDomain == "OnboardingRefusedException: The application logger has no domain in the catalog to put customers under.");
            because.ItsTrue($"and one with two ({outcome.TwoDomains})", outcome.TwoDomains.Contains("has 2 domains in the catalog (twice.one, twice.two)", StringComparison.Ordinal));
            because.ItsTrue($"and an unknown application ({outcome.UnknownApplication})", outcome.UnknownApplication == "OnboardingRefusedException: The catalog has no application nothing.");
            because.ItsTrue($"and an order naming nothing to set up ({outcome.Empty})", outcome.Empty == "OnboardingRefusedException: The order names no bundle and no applications.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindOnlyVerifiedHosts()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FindOnlyVerifiedHosts));

        When.A<OnboardingStepsShould>("saves a host on a customer's own domain before its DNS record is checked", () => this, _ =>
        {
            RepositoryHostStore hosts = new RepositoryHostStore(store);
            hosts.Add(new HostData { Host = "id.contoso.com", OrganizationHandle = "contoso", ApplicationHandle = "identity", Level = "prod", Kind = nameof(HostKind.CustomerDomain), Verified = false });
            hosts.Add(new HostData { Host = "contoso.whoiam.is", OrganizationHandle = "contoso", ApplicationHandle = "identity", Level = "prod", Verified = true });
            IHostDirectory directory = hosts;
            IHostStore raw = hosts;
            return new VerifiedOutcome(directory.Find("id.contoso.com") is null, raw.Find("id.contoso.com") is not null, directory.Find("CONTOSO.whoiam.is.")?.OrganizationHandle, directory.Find("nobody.whoiam.is") is null);
        })
        .TheTest
        .ShouldPass<VerifiedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the directory doesn't find the unverified customer domain", outcome.UnverifiedHidden);
            because.ItsTrue("though the store has it", outcome.StoreHasIt);
            because.ItsTrue($"a verified host is found in any case ({outcome.VerifiedOwner})", outcome.VerifiedOwner == "contoso");
            because.ItsTrue("and an unknown host isn't", outcome.UnknownHidden);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheLedgerInARepository()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(KeepTheLedgerInARepository));

        When.A<OnboardingStepsShould>("records a step, updates it, and records another order", () => this, _ =>
        {
            RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(store);
            ledger.Record(new OnboardingStepRecord("contoso@dev", "hosts", OnboardingStepStatus.Failed, new[] { "host:a" }, "boom"));
            ledger.Record(new OnboardingStepRecord("contoso@dev", "hosts", OnboardingStepStatus.Applied, new[] { "host:a", "host:b" }, null));
            ledger.Record(new OnboardingStepRecord("contoso@test", "hosts", OnboardingStepStatus.Started, Array.Empty<string>(), null));
            OnboardingStepRecord? dev = ledger.Find("contoso@dev", "hosts");
            return new LedgerOutcome(dev?.Status, dev?.Created.ToList() ?? new List<string>(), dev?.Failure, ledger.Find("contoso@dev").Count, ledger.Find("contoso@test", "hosts")?.Created.Count, store.RetrieveAll<OnboardingStepData>().Count());
        })
        .TheTest
        .ShouldPass<LedgerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the update replaced the record ({outcome.Status}, {string.Join(",", outcome.Created)}, {outcome.Failure ?? "no failure"})", outcome.Status == OnboardingStepStatus.Applied && outcome.Created.SequenceEqual(new[] { "host:a", "host:b" }) && outcome.Failure is null);
            because.ItsTrue("each order keeps its own records", outcome.DevRecords == 1 && outcome.TestCreated == 0);
            because.ItsTrue($"two rows in all ({outcome.Rows})", outcome.Rows == 2);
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

    private sealed record RefusalsOutcome(Dictionary<string, string> Refusals, string NoName, bool NothingWritten, string? FabrikamName);

    private sealed record LifecycleOutcome(List<string> Plan, bool PlannedNothingWritten, OnboardingResult First, List<string> Hosts, OnboardingResult Second, int HostRowsAfterSecond, OnboardingResult Undo, bool OrganizationGone, int HostRowsAfterUndo);

    private sealed record LeaveOutcome(OnboardingResult Refused, bool OrganizationKept, string? MovedHostOwner);

    private sealed record TakenOutcome(string Taken, string Direct, bool NoOrganization, string UnknownBundle, string NoDomain, string TwoDomains, string UnknownApplication, string Empty);

    private sealed record VerifiedOutcome(bool UnverifiedHidden, bool StoreHasIt, string? VerifiedOwner, bool UnknownHidden);

    private sealed record LedgerOutcome(OnboardingStepStatus? Status, List<string> Created, string? Failure, int DevRecords, int? TestCreated, int Rows);
}
