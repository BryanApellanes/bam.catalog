using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Test;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The organization, brand and host steps against a real store and the name-claims double (bam.protocol#356 replaces
/// the double): setting up, refusing before writing, and leaving what the run didn't make.
/// </summary>
[UnitTestMenu("Onboarding steps Should", Selector = "onboardsteps")]
public class OnboardingStepsShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = OnboardingStores.Contoso;

    [UnitTest]
    public void RefuseUnsafeReservedOrTakenHandlesBeforeWriting()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseUnsafeReservedOrTakenHandlesBeforeWriting));

        When.A<OnboardingStepsShould>("tries handles that aren't host labels, are reserved, taken, claimed or retired (bamtk#518)", () => this, _ =>
        {
            EncryptedProfileRepository repository = new EncryptedProfileRepository(store);
            ProfileManager profiles = new ProfileManager(repository);
            profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = "fabrikam", Name = "Fabrikam" });
            profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = "litware", Name = "Litware" });
            profiles.RemoveOrganization("litware");
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.Put(new NameClaim("northwind", NameKind.Organization, TenantIds.New(), "northwind@test", NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            Dictionary<string, string> refusals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string handle in new[] { "Contoso", "con_toso", "-contoso", "xn--contoso", "www", "id", "logger", "retail", "fabrikam", "northwind", "litware" })
            {
                refusals[handle] = OnboardingStores.Catch(() => run.Apply(Contoso with { OrganizationHandle = handle, Name = "Someone" }, "owner"));
            }
            string noName = OnboardingStores.Catch(() => run.Apply(Contoso with { Name = " " }, "owner"));
            string noReference = OnboardingStores.Catch(() => run.Plan(Contoso with { ListingReference = null }));
            string unlistedNoReference = OnboardingStores.Catch(() => run.Plan(Contoso with { Listing = OnboardingListing.Unlisted, ListingReference = null }));
            bool nothingWritten = profiles.FindOrganizationByHandle("contoso") is null
                && new[] { "Contoso", "www", "id", "logger", "retail" }.All(handle => profiles.FindOrganizationByHandle(handle) is null)
                && store.RetrieveAll<HostData>().Count() == 0
                && store.RetrieveAll<OnboardingStepData>().Count() == 0
                && store.RetrieveAll<OnboardingOrderData>().Count() == 0
                && store.RetrieveAll<ListingAnswerData>().Count() == 0
                && claims.Writes == 0;
            return new RefusalsOutcome(refusals, noName, noReference, unlistedNoReference, nothingWritten, profiles.FindOrganizationByHandle("fabrikam")?.Name);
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
            because.ItsTrue($"a handle an organization registered before claims holds is refused ({outcome.Refusals["fabrikam"]})", outcome.Refusals["fabrikam"] == "OnboardingRefusedException: The handle fabrikam is already taken by another organization.");
            because.ItsTrue($"so is one another order claimed ({outcome.Refusals["northwind"]})", outcome.Refusals["northwind"] == "OnboardingRefusedException: The handle northwind is already taken by another organization.");
            because.ItsTrue($"and a retired one, up front ({outcome.Refusals["litware"]})", outcome.Refusals["litware"] == "OnboardingRefusedException: The handle litware is retired.");
            because.ItsTrue($"so is an order with no name ({outcome.NoName})", outcome.NoName == "OnboardingRefusedException: The order has no organization name.");
            because.ItsTrue($"a listed order needs a reference to where the customer agreed ({outcome.NoReference})", outcome.NoReference == "OnboardingRefusedException: A listed order needs a reference to where the customer agreed (an email's date, a form's id).");
            because.ItsTrue($"an unlisted one doesn't ({outcome.UnlistedNoReference})", outcome.UnlistedNoReference == "no exception");
            because.ItsTrue("nothing was written: no organization, claim, answer, host or ledger row", outcome.NothingWritten);
            because.ItsTrue($"and fabrikam is untouched ({outcome.FabrikamName})", outcome.FabrikamName == "Fabrikam");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SetUpACustomerClaimFirstAndUndoIt()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(SetUpACustomerClaimFirstAndUndoIt));

        When.A<OnboardingStepsShould>("onboards contoso with fourthcoffee on the both bundle at dev, applies again, then undoes", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            OnboardingOrder order = Contoso with { Applications = Array.Empty<string>(), BundleHandle = "both", Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } } };
            OnboardingPlan plan = run.Plan(order);
            bool plannedNothingWritten = profiles.FindOrganizationByHandle("contoso") is null && store.RetrieveAll<HostData>().Count() == 0 && claims.Writes == 0;
            OnboardingResult first = run.Apply(order, "owner-account");
            NameClaim organization = claims.Peek("contoso")!;
            NameClaim brand = claims.Peek("fourthcoffee")!;
            ListingAnswerData? answer = new RepositoryListingAnswers(store).Find(organization.TenantId);
            List<string> hosts = store.RetrieveAll<HostData>().Select(host => $"{host.Host}>{host.ApplicationHandle}>{host.TenantId == organization.TenantId}>{host.Kind}").OrderBy(host => host, StringComparer.Ordinal).ToList();
            List<string> brands = store.RetrieveAll<BrandData>().Select(row => $"{row.Handle}>{row.IsDefault}>{row.TenantId == organization.TenantId}").OrderBy(row => row, StringComparer.Ordinal).ToList();
            OnboardingResult second = run.Apply(order, "owner-account");
            OnboardingResult undo = run.Undo(order.Key, "owner-account");
            return new LifecycleOutcome(
                plan.Steps.SelectMany(step => step.Changes).ToList(),
                plannedNothingWritten,
                first,
                organization,
                brand,
                answer,
                hosts,
                brands,
                second,
                undo,
                profiles.FindOrganizationByHandle("contoso") is null,
                store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count(),
                claims.Peek("contoso")!.State,
                claims.Peek("fourthcoffee")!.State);
        })
        .TheTest
        .ShouldPass<LifecycleOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan claims first, records the answer, registers, saves brands and says why there's no platform host ({string.Join(" | ", outcome.Plan)})", outcome.Plan.SequenceEqual(new[]
            {
                "Claim the name contoso for contoso@dev with a new tenant id.",
                "Record the listing answer: listed (agreed: email 2026-12-20).",
                "Register the organization contoso (Contoso).",
                "Save the default brand contoso (Contoso).",
                "Claim the brand name fourthcoffee for this order's tenant.",
                "Save the brand fourthcoffee (Fourth Coffee).",
                "No host here for digital-operations: its application gives contoso its address.",
                "Add contoso.dev.whoiam.is for identity.",
                "Add fourthcoffee.dev.whoiam.is for identity.",
            }));
            because.ItsTrue("and writes nothing", outcome.PlannedNothingWritten);
            because.ItsTrue($"apply ran every step ({string.Join(",", outcome.First.Done)})", outcome.First.Finished && outcome.First.Done.SequenceEqual(new[] { "organization", "brands", "hosts" }));
            because.ItsTrue("the organization's claim names this order with an opaque tenant id, a lowercase 26-character ULID", outcome.Organization.OrderKey == "contoso@dev" && outcome.Organization.Kind == NameKind.Organization && TenantIds.IsValid(outcome.Organization.TenantId) && !outcome.Organization.TenantId.Contains("contoso", StringComparison.Ordinal));
            because.ItsTrue("the brand's claim has the same tenant", outcome.Brand.TenantId == outcome.Organization.TenantId && outcome.Brand.Kind == NameKind.Brand && outcome.Brand.OrderKey == "contoso@dev");
            because.ItsTrue($"the listing answer is stored with who, when and where ({outcome.Answer?.Answer}, {outcome.Answer?.RecordedBy}, {outcome.Answer?.Reference})",
                outcome.Answer is not null && outcome.Answer.Answer == "Listed" && outcome.Answer.RecordedBy == "owner-account" && outcome.Answer.Reference == "email 2026-12-20" && (DateTime.UtcNow - outcome.Answer.RecordedUtc) < TimeSpan.FromMinutes(5));
            because.ItsTrue($"hosts are the tenant's, for identity only ({string.Join(" ", outcome.Hosts)})", outcome.Hosts.SequenceEqual(new[] { "contoso.dev.whoiam.is>identity>True>Organization", "fourthcoffee.dev.whoiam.is>identity>True>Brand" }));
            because.ItsTrue($"the default brand and fourthcoffee are saved ({string.Join(" ", outcome.Brands)})", outcome.Brands.SequenceEqual(new[] { "contoso>True>True", "fourthcoffee>False>True" }));
            because.ItsTrue($"a second apply changes nothing ({outcome.Second.Skipped.Count})", outcome.Second.Finished && outcome.Second.Done.Count == 0 && outcome.Second.Skipped.Count == 3);
            because.ItsTrue($"undo took back hosts, brands, then the organization ({string.Join(",", outcome.Undo.Done)})", outcome.Undo.Finished && outcome.Undo.Done.SequenceEqual(new[] { "hosts", "brands", "organization" }));
            because.ItsTrue("so nothing the run made is left", outcome.OrganizationGone && outcome.RowsLeft == 0);
            because.ItsTrue($"and both names are held for this customer, as undo says ({string.Join(" | ", outcome.Undo.Notes)})", outcome.OrganizationState == NameClaimState.Held && outcome.BrandState == NameClaimState.Held
                && outcome.Undo.Notes.Contains("fourthcoffee: held for this customer.") && outcome.Undo.Notes.Contains("contoso: held for this customer."));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveWhatTheRunDidntMake()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(LeaveWhatTheRunDidntMake));

        When.A<OnboardingStepsShould>("undoes contoso while a member has joined it, and northwind after its host was handed to another tenant", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, occupancy);
            run.Apply(Contoso, "owner");
            int rowsBefore = store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count();

            occupancy.Set(claims.Peek("contoso")!.TenantId, new TenantOccupancyResult.HoldsPeople(1, 0, 0, 0));
            claims.Calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(Contoso.Key, "owner"));
            int rowsAfter = store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count();
            bool organizationKept = profiles.FindOrganizationByHandle("contoso") is not null;
            NameClaimState stateAfterRefusal = claims.Peek("contoso")!.State;
            int claimWrites = claims.Calls.Count(call => !call.StartsWith("Owner", StringComparison.Ordinal));
            OnboardingUndoState? ledgerState = new RepositoryOnboardingLedger(store).FindOrder(Contoso.Key)?.UndoState;
            string applyAfterRefusal = OnboardingStores.Catch(() => run.Apply(Contoso, "owner"));

            RepositoryHostStore hosts = new RepositoryHostStore(store);
            OnboardingOrder northwind = Contoso with { OrganizationHandle = "northwind", Name = "Northwind" };
            run.Apply(northwind, "owner");
            HostData moved = ((IHostStore)hosts).Find("northwind.dev.whoiam.is")!;
            moved.TenantId = "t-fabrikam";
            store.Update(moved);
            run.Undo(northwind.Key, "owner");
            return new LeaveOutcome(refused, rowsBefore, rowsAfter, organizationKept, stateAfterRefusal, claimWrites, ledgerState, applyAfterRefusal, ((IHostStore)hosts).Find("northwind.dev.whoiam.is")?.TenantId);
        })
        .TheTest
        .ShouldPass<LeaveOutcome>((because, outcome) =>
        {
            because.ItsTrue($"undo is refused, naming the people ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. organization: the organization holds people (1 members, 0 admins, 0 operators, 0 pending acceptances)");
            because.ItsTrue($"and nothing changed: no host, brand or answer removed ({outcome.RowsBefore} rows, then {outcome.RowsAfter})", outcome.RowsBefore == outcome.RowsAfter && outcome.RowsBefore > 0);
            because.ItsTrue("the organization is still there", outcome.OrganizationKept);
            because.ItsTrue($"no name was held ({outcome.StateAfterRefusal}, {outcome.ClaimWrites} claim writes)", outcome.StateAfterRefusal == NameClaimState.Claimed && outcome.ClaimWrites == 0);
            because.ItsTrue($"the order isn't left with an undo under way ({outcome.LedgerState})", outcome.LedgerState == OnboardingUndoState.None);
            because.ItsTrue($"so apply still works ({outcome.ApplyAfterRefusal})", outcome.ApplyAfterRefusal == "no exception");
            because.ItsTrue($"a host the run recorded but that now belongs to another tenant stays ({outcome.MovedHostTenant})", outcome.MovedHostTenant == "t-fabrikam");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAHostAnotherOrganizationHolds()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseAHostAnotherOrganizationHolds));

        When.A<OnboardingStepsShould>("applies an order whose host another tenant holds, and orders the catalog can't place", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            RepositoryHostStore hosts = new RepositoryHostStore(store);
            OnboardingRun run = OnboardingStores.Run(profiles, store, new MemoryNameClaims());
            hosts.Add(new HostData { Host = "Contoso.Dev.WhoIAm.is.", TenantId = "t-other", ApplicationHandle = "identity", Level = "dev", Verified = true });
            string taken = OnboardingStores.Catch(() => run.Apply(Contoso, "owner"));
            string direct = OnboardingStores.Catch(() => hosts.Add(new HostData { Host = "contoso.dev.whoiam.is", TenantId = "t-contoso" }));
            OnboardingOrder acme = Contoso with { OrganizationHandle = "acme", Name = "Acme", Applications = Array.Empty<string>() };
            string unknownBundle = OnboardingStores.Catch(() => run.Plan(acme with { BundleHandle = "platinum" }));
            string twoDomains = OnboardingStores.Catch(() => run.Plan(acme with { Applications = new[] { "twice" } }));
            string unknownApplication = OnboardingStores.Catch(() => run.Plan(acme with { Applications = new[] { "nothing" } }));
            string empty = OnboardingStores.Catch(() => run.Plan(acme));
            return new TakenOutcome(taken, direct, profiles.FindOrganizationByHandle("contoso") is null, unknownBundle, twoDomains, unknownApplication, empty);
        })
        .TheTest
        .ShouldPass<TakenOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a host held by another tenant refuses the order, matching in any case ({outcome.Taken})", outcome.Taken == "OnboardingRefusedException: contoso.dev.whoiam.is is already held by another organization.");
            because.ItsTrue("before the organization was registered", outcome.NoOrganization);
            because.ItsTrue($"the store refuses a second entry for the name ({outcome.Direct})", outcome.Direct == "InvalidOperationException: contoso.dev.whoiam.is is already held.");
            because.ItsTrue($"an unknown bundle is refused ({outcome.UnknownBundle})", outcome.UnknownBundle == "OnboardingRefusedException: The catalog has no bundle platinum.");
            because.ItsTrue($"a named-host application whose catalog gives it two domains is refused ({outcome.TwoDomains})", outcome.TwoDomains.Contains("has 2 domains that take customer hosts (twice.one, twice.two)", StringComparison.Ordinal));
            because.ItsTrue($"and an unknown application ({outcome.UnknownApplication})", outcome.UnknownApplication == "OnboardingRefusedException: The catalog has no application nothing.");
            because.ItsTrue($"and an order naming nothing to set up ({outcome.Empty})", outcome.Empty == "OnboardingRefusedException: The order names no bundle and no applications.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindOnlyVerifiedListedHosts()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FindOnlyVerifiedListedHosts));

        When.A<OnboardingStepsShould>("looks up hosts that are unverified, listed, unlisted, and of a tenant with no stored answer", () => this, _ =>
        {
            RepositoryListingAnswers answers = new RepositoryListingAnswers(store);
            answers.Record(new ListingAnswerData { TenantId = "t-contoso", Answer = nameof(OnboardingListing.Listed), RecordedBy = "owner", RecordedUtc = DateTime.UtcNow, Reference = "email" });
            answers.Record(new ListingAnswerData { TenantId = "t-fabrikam", Answer = nameof(OnboardingListing.Unlisted), RecordedBy = "owner", RecordedUtc = DateTime.UtcNow });
            RepositoryHostStore hosts = new RepositoryHostStore(store, answers);
            hosts.Add(new HostData { Host = "pending.whoiam.is", TenantId = "t-contoso", ApplicationHandle = "identity", Level = "prod", Verified = false });
            hosts.Add(new HostData { Host = "contoso.whoiam.is", TenantId = "t-contoso", ApplicationHandle = "identity", Level = "prod", Verified = true });
            hosts.Add(new HostData { Host = "fabrikam.whoiam.is", TenantId = "t-fabrikam", ApplicationHandle = "identity", Level = "prod", Verified = true });
            hosts.Add(new HostData { Host = "litware.whoiam.is", TenantId = "t-litware", ApplicationHandle = "identity", Level = "prod", Verified = true });
            IHostDirectory directory = hosts;
            IHostStore raw = hosts;
            return new VerifiedOutcome(directory.Find("pending.whoiam.is") is null, raw.Find("pending.whoiam.is") is not null, directory.Find("CONTOSO.whoiam.is.")?.TenantId, directory.Find("fabrikam.whoiam.is") is null, directory.Find("litware.whoiam.is") is null, directory.Find("nobody.whoiam.is") is null, answers.Read("t-litware"));
        })
        .TheTest
        .ShouldPass<VerifiedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the directory doesn't find an unverified host", outcome.UnverifiedHidden);
            because.ItsTrue("though the store has it", outcome.StoreHasIt);
            because.ItsTrue($"a verified, listed host is found in any case, by tenant ({outcome.ListedTenant})", outcome.ListedTenant == "t-contoso");
            because.ItsTrue("an unlisted customer's host isn't", outcome.UnlistedHidden);
            because.ItsTrue($"nor one whose tenant has no stored answer, which reads as unlisted ({outcome.MissingAnswerReads})", outcome.MissingAnswerHidden && outcome.MissingAnswerReads == OnboardingListing.Unlisted);
            because.ItsTrue("and an unknown host isn't", outcome.UnknownHidden);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheLedgerInARepository()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(KeepTheLedgerInARepository));

        When.A<OnboardingStepsShould>("records a step, updates it, records another order, and keeps the stored order", () => this, _ =>
        {
            RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(store);
            ledger.Record(new OnboardingStepRecord("contoso@dev", "hosts", OnboardingStepStatus.Failed, new[] { "host:a" }, "boom", "alice", "h1"));
            ledger.Record(new OnboardingStepRecord("contoso@dev", "hosts", OnboardingStepStatus.Applied, new[] { "host:a", "host:b" }, null, "bob", "h2"));
            ledger.Record(new OnboardingStepRecord("contoso@test", "hosts", OnboardingStepStatus.Started, Array.Empty<string>(), null, "alice", "h3"));
            ledger.RecordOrder(new OnboardingOrderRecord("contoso@dev", "h1", "{}", "alice", OnboardingUndoState.None));
            ledger.RecordOrder(new OnboardingOrderRecord("contoso@dev", Contoso.ContentHash, Contoso.Normalised, "bob", OnboardingUndoState.Holding));
            OnboardingStepRecord? dev = ledger.Find("contoso@dev", "hosts");
            OnboardingOrderRecord? order = ledger.FindOrder("contoso@dev");
            return new LedgerOutcome(dev?.Actor + "/" + dev?.ContentHash, dev?.Status, dev?.Created.ToList() ?? new List<string>(), dev?.Failure, ledger.Find("contoso@dev").Count, ledger.Find("contoso@test", "hosts")?.Created.Count, store.RetrieveAll<OnboardingStepData>().Count(),
                order, store.RetrieveAll<OnboardingOrderData>().Count(), ledger.FindOrder("contoso@test"), order is null ? null : OnboardingOrder.FromNormalised(order.NormalisedOrder).ContentHash);
        })
        .TheTest
        .ShouldPass<LedgerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the update replaced the record ({outcome.Status}, {string.Join(",", outcome.Created)}, {outcome.Failure ?? "no failure"})", outcome.Status == OnboardingStepStatus.Applied && outcome.Created.SequenceEqual(new[] { "host:a", "host:b" }) && outcome.Failure is null);
            because.ItsTrue($"the update kept the actor and contents it ran with ({outcome.Ran})", outcome.Ran == "bob/h2");
            because.ItsTrue("each order keeps its own records", outcome.DevRecords == 1 && outcome.TestCreated == 0);
            because.ItsTrue($"two step rows in all ({outcome.Rows})", outcome.Rows == 2);
            because.ItsTrue("the stored order was replaced, with its actor and undo state", outcome.Order is not null && outcome.Order.Actor == "bob" && outcome.Order.UndoState == OnboardingUndoState.Holding && outcome.OrderRows == 1 && outcome.OtherOrder is null);
            because.ItsTrue("and the stored text rebuilds the same order", outcome.RebuiltHash == Contoso.ContentHash);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record RefusalsOutcome(Dictionary<string, string> Refusals, string NoName, string NoReference, string UnlistedNoReference, bool NothingWritten, string? FabrikamName);

    private sealed record LifecycleOutcome(List<string> Plan, bool PlannedNothingWritten, OnboardingResult First, NameClaim Organization, NameClaim Brand, ListingAnswerData? Answer, List<string> Hosts, List<string> Brands, OnboardingResult Second, OnboardingResult Undo, bool OrganizationGone, int RowsLeft, NameClaimState OrganizationState, NameClaimState BrandState);

    private sealed record LeaveOutcome(string Refused, int RowsBefore, int RowsAfter, bool OrganizationKept, NameClaimState StateAfterRefusal, int ClaimWrites, OnboardingUndoState? LedgerState, string ApplyAfterRefusal, string? MovedHostTenant);

    private sealed record TakenOutcome(string Taken, string Direct, bool NoOrganization, string UnknownBundle, string TwoDomains, string UnknownApplication, string Empty);

    private sealed record VerifiedOutcome(bool UnverifiedHidden, bool StoreHasIt, string? ListedTenant, bool UnlistedHidden, bool MissingAnswerHidden, bool UnknownHidden, OnboardingListing MissingAnswerReads);

    private sealed record LedgerOutcome(string Ran, OnboardingStepStatus? Status, List<string> Created, string? Failure, int DevRecords, int? TestCreated, int Rows, OnboardingOrderRecord? Order, int OrderRows, OnboardingOrderRecord? OtherOrder, string? RebuiltHash);
}
