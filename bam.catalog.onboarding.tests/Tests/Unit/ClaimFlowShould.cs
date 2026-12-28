using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Test;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The claim-first flow against the name-claims double (bam.protocol#356 replaces it; threeheadz-tracker#94, revision
/// 13, Name claims and Changing and removing customers): resume adopts only what this order can prove it made, undo
/// checks, holds, checks again and gives names back with Unhold when refused, and a corrected order reclaims.
/// </summary>
[UnitTestMenu("Claim flow Should", Selector = "claimflow")]
public class ClaimFlowShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = OnboardingStores.Contoso;

    private static readonly string Crashed = TenantIds.New();

    private static readonly string Other = TenantIds.New();

    private static readonly OnboardingOrder ContosoWithBrand = Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } } };

    [UnitTest]
    public void AdoptOnlyAClaimThisOrderMade()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(AdoptOnlyAClaimThisOrderMade));

        When.A<ClaimFlowShould>("resumes contoso after a crash between its claim and its organization, and fabrikam after someone else registered it", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(store);
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);

            // The crash: the claim landed, the ledger says Started with nothing created, no organization.
            ledger.RecordOrder(new OnboardingOrderRecord(Contoso.Key, Contoso.ContentHash, Contoso.Normalised, "owner", OnboardingUndoState.None));
            ledger.Record(new OnboardingStepRecord(Contoso.Key, "organization", OnboardingStepStatus.Started, Array.Empty<string>(), null, "owner", Contoso.ContentHash));
            claims.Put(new NameClaim("contoso", NameKind.Organization, Crashed, Contoso.Key, NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            List<string> resumePlan = run.Plan(Contoso).Steps.First().Changes.ToList();
            OnboardingResult resumed = run.Apply(Contoso, "owner");
            string hostTenant = store.RetrieveAll<HostData>().Single().TenantId;
            string? answerTenant = new RepositoryListingAnswers(store).Find(Crashed)?.TenantId;

            // Someone else's: fabrikam registered after this run stopped, with no claim naming this order.
            OnboardingOrder fabrikam = Contoso with { OrganizationHandle = "fabrikam", Name = "Fabrikam" };
            ledger.Record(new OnboardingStepRecord(fabrikam.Key, "organization", OnboardingStepStatus.Started, Array.Empty<string>(), null, "owner", fabrikam.ContentHash));
            profiles.RegisterOrganization(new OrganizationRegistrationData { Handle = "fabrikam", Name = "Fabrikam" });
            string notOurs = OnboardingStores.Catch(() => run.Apply(fabrikam, "owner"));

            // And a claim for the same handle by another order is never adopted.
            OnboardingOrder northwind = Contoso with { OrganizationHandle = "northwind", Name = "Northwind" };
            claims.Put(new NameClaim("northwind", NameKind.Organization, Other, "northwind@test", NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            string otherOrder = OnboardingStores.Catch(() => run.Apply(northwind, "owner"));
            return new AdoptOutcome(resumePlan, resumed, claims.Peek("contoso")!.TenantId, hostTenant, answerTenant, profiles.FindOrganizationByHandle("contoso") is not null, notOurs, otherOrder);
        })
        .TheTest
        .ShouldPass<AdoptOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan adopts the claim it made ({outcome.ResumePlan[0]})", outcome.ResumePlan[0] == $"Adopt the claim on contoso this order already made (tenant {Crashed}).");
            because.ItsTrue($"the resume finishes ({outcome.Resumed.Failure ?? "finished"})", outcome.Resumed.Finished);
            because.ItsTrue("keeping the claim's tenant for the answer and the host, and registering the organization",
                outcome.ClaimTenant == Crashed && outcome.HostTenant == Crashed && outcome.AnswerTenant == Crashed && outcome.Registered);
            because.ItsTrue($"an organization nothing proves this order made is refused ({outcome.NotOurs})", outcome.NotOurs == "OnboardingRefusedException: The organization fabrikam exists, and nothing proves this order made it. Check it by hand before resuming.");
            because.ItsTrue($"and a claim by another order is never adopted ({outcome.OtherOrder})", outcome.OtherOrder == "OnboardingRefusedException: The handle northwind is already taken by another organization.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void HoldEveryNameEvenWithAPublishedMark()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(HoldEveryNameEvenWithAPublishedMark));

        When.A<ClaimFlowShould>("applies contoso with fourthcoffee, has contoso's certificate approved, then undoes", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            string tenant = claims.Peek("contoso")!.TenantId;
            claims.MarkLiveAsync("contoso", tenant, NameMark.Published, null).GetAwaiter().GetResult();
            claims.Calls.Clear();
            OnboardingResult undone = run.Undo(ContosoWithBrand.Key, "owner");
            return new HoldOutcome(undone, claims.Peek("contoso")!, claims.Peek("fourthcoffee")!, claims.Calls.Where(call => call.StartsWith("Hold", StringComparison.Ordinal) || call.StartsWith("Release", StringComparison.Ordinal) || call.StartsWith("Unhold", StringComparison.Ordinal)).ToList());
        })
        .TheTest
        .ShouldPass<HoldOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the undo finished ({outcome.Undone.Failure ?? "finished"})", outcome.Undone.Finished);
            because.ItsTrue($"both names were held, never released or unheld ({string.Join(", ", outcome.Calls)})", outcome.Calls.SequenceEqual(new[] { "Hold fourthcoffee", "Hold contoso" }));
            because.ItsTrue("contoso is held with its published mark kept", outcome.Organization.State == NameClaimState.Held && outcome.Organization.Marks.Single().Mark == NameMark.Published);
            because.ItsTrue("fourthcoffee, never published, is held too", outcome.Brand.State == NameClaimState.Held && outcome.Brand.Marks.Count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseUndoOnAMemberMarkBeforeHoldingAnything()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseUndoOnAMemberMarkBeforeHoldingAnything));

        When.A<ClaimFlowShould>("undoes contoso after an invitation was accepted (a member mark)", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(Contoso, "owner");
            claims.MarkLiveAsync("contoso", claims.Peek("contoso")!.TenantId, NameMark.Member, "acceptance-1").GetAwaiter().GetResult();
            claims.Calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(Contoso.Key, "owner"));
            return new MemberOutcome(refused, claims.Calls.Count(call => call.StartsWith("Hold", StringComparison.Ordinal)), claims.Peek("contoso")!.State, store.RetrieveAll<HostData>().Count(), profiles.FindOrganizationByHandle("contoso") is not null);
        })
        .TheTest
        .ShouldPass<MemberOutcome>((because, outcome) =>
        {
            because.ItsTrue($"undo is refused, naming the mark ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. organization: contoso carries a live mark (member)");
            because.ItsTrue($"nothing was held ({outcome.Holds})", outcome.Holds == 0 && outcome.State == NameClaimState.Claimed);
            because.ItsTrue("and nothing removed", outcome.Hosts == 1 && outcome.OrganizationKept);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void GiveNamesBackWhenAHoldIsRefused()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(GiveNamesBackWhenAHoldIsRefused));

        When.A<ClaimFlowShould>("undoes contoso while an invitation is accepted between the first check and the holds", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            // The acceptance races the undo: it lands during the first check, after fourthcoffee was checked.
            RacingLiveCheck racing = new RacingLiveCheck("invitations", () => claims.MarkLiveAsync("contoso", claims.Peek("contoso")!.TenantId, NameMark.Member, "acceptance-1").GetAwaiter().GetResult());
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, racing);
            run.Apply(ContosoWithBrand, "owner");
            claims.Calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            OnboardingOrderRecord? order = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key);
            return new RefusedHoldOutcome(refused, claims.Peek("fourthcoffee")!.State, claims.Peek("contoso")!, claims.Calls.Where(call => !call.StartsWith("Owner", StringComparison.Ordinal) && !call.StartsWith("MarkLive", StringComparison.Ordinal)).ToList(),
                order?.UndoState, store.RetrieveAll<HostData>().Count(), store.RetrieveAll<BrandData>().Count(), profiles.FindOrganizationByHandle("contoso") is not null);
        })
        .TheTest
        .ShouldPass<RefusedHoldOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the refused hold stops the undo ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. organization: contoso couldn't be held: it carries a live mark. Every name was given back.");
            because.ItsTrue($"fourthcoffee was held, then given back with Unhold ({string.Join(", ", outcome.Calls)})", outcome.Calls.SequenceEqual(new[] { "Hold fourthcoffee", "Hold contoso", "Unhold fourthcoffee", "Unhold contoso" }) && outcome.BrandState == NameClaimState.Claimed);
            because.ItsTrue("contoso keeps its tenant and its member mark", outcome.Organization.State == NameClaimState.Claimed && outcome.Organization.Marks.Single().Mark == NameMark.Member);
            because.ItsTrue($"the ledger shows no undo under way ({outcome.State})", outcome.State == OnboardingUndoState.None);
            because.ItsTrue("and nothing was removed", outcome.Hosts == 2 && outcome.Brands == 2 && outcome.OrganizationKept);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CheckAgainAfterTheHolds()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(CheckAgainAfterTheHolds));

        When.A<ClaimFlowShould>("undoes contoso while billing says not live at the first check and live at the second", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            FixedLiveCheck billing = new FixedLiveCheck("billing", LiveAnswer.No, LiveAnswer.Yes);
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, billing);
            run.Apply(ContosoWithBrand, "owner");
            claims.Calls.Clear();
            string refused = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            return new SecondCheckOutcome(refused, billing.Calls, claims.Calls.Where(call => call.StartsWith("Hold", StringComparison.Ordinal) || call.StartsWith("Unhold", StringComparison.Ordinal)).ToList(),
                claims.Peek("contoso")!.State, claims.Peek("fourthcoffee")!.State, store.RetrieveAll<HostData>().Count(), profiles.FindOrganizationByHandle("contoso") is not null, billing.LastSubject?.TenantId == claims.Peek("contoso")!.TenantId);
        })
        .TheTest
        .ShouldPass<SecondCheckOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the second check refuses ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: Nothing was undone. billing says the customer is live. Sources asked: billing: live. Every name was given back.");
            because.ItsTrue($"billing was asked twice, about the run's tenant ({outcome.BillingCalls})", outcome.BillingCalls == 2 && outcome.AskedAboutTenant);
            because.ItsTrue($"every name was held, then given back ({string.Join(", ", outcome.Calls)})", outcome.Calls.SequenceEqual(new[] { "Hold fourthcoffee", "Hold contoso", "Unhold fourthcoffee", "Unhold contoso" }));
            because.ItsTrue("so both are claimed again", outcome.OrganizationState == NameClaimState.Claimed && outcome.BrandState == NameClaimState.Claimed);
            because.ItsTrue("and nothing was removed", outcome.Hosts == 2 && outcome.OrganizationKept);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishAnUndoThatStoppedBetweenItsHoldsAndUnholds()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FinishAnUndoThatStoppedBetweenItsHoldsAndUnholds));

        When.A<ClaimFlowShould>("applies contoso, crashes an undo after its holds, then applies again", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            RepositoryOnboardingLedger ledger = new RepositoryOnboardingLedger(store);
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            string tenant = claims.Peek("contoso")!.TenantId;
            claims.HoldAsync("fourthcoffee", tenant, ContosoWithBrand.Key, "u1").GetAwaiter().GetResult();
            claims.HoldAsync("contoso", tenant, ContosoWithBrand.Key, "u1").GetAwaiter().GetResult();
            ledger.RecordOrder(ledger.FindOrder(ContosoWithBrand.Key)! with { UndoState = OnboardingUndoState.Holding, UndoId = "u1" });
            OnboardingResult applied = run.Apply(ContosoWithBrand, "owner");
            return new CrashOutcome(applied, claims.Peek("contoso")!.State, claims.Peek("fourthcoffee")!.State, claims.Peek("contoso")!.TenantId == tenant, ledger.FindOrder(ContosoWithBrand.Key)?.UndoState);
        })
        .TheTest
        .ShouldPass<CrashOutcome>((because, outcome) =>
        {
            because.ItsTrue($"apply finishes the interrupted undo by giving the names back ({string.Join(" | ", outcome.Applied.Notes)})", outcome.Applied.Finished && outcome.Applied.Notes.SequenceEqual(new[] { "brands: names given back.", "organization: names given back." }));
            because.ItsTrue("both are claimed again, with the same tenant", outcome.OrganizationState == NameClaimState.Claimed && outcome.BrandState == NameClaimState.Claimed && outcome.SameTenant);
            because.ItsTrue($"and the ledger shows no undo under way ({outcome.State})", outcome.State == OnboardingUndoState.None);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReclaimHeldNamesWithACorrectedOrder()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(ReclaimHeldNamesWithACorrectedOrder));

        When.A<ClaimFlowShould>("undoes contoso after its certificate was approved, then applies a corrected contoso with and without --corrects", () => this, _ =>
        {
            // Profiles that, as after bam.protocol#356, hold a deleted handle instead of retiring it.
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            string oldTenant = claims.Peek("contoso")!.TenantId;
            claims.MarkLiveAsync("contoso", oldTenant, NameMark.Published, null).GetAwaiter().GetResult();
            run.Undo(ContosoWithBrand.Key, "owner");
            OnboardingOrder corrected = ContosoWithBrand with { Name = "Contoso Ltd" };
            string withoutCorrects = OnboardingStores.Catch(() => run.Apply(corrected, "owner"));
            List<string> plan = run.Plan(corrected with { Corrects = "contoso@dev" }).Steps.SelectMany(step => step.Changes).Where(line => line.StartsWith("Take back", StringComparison.Ordinal)).ToList();
            OnboardingResult applied = run.Apply(corrected with { Corrects = "contoso@dev" }, "owner");
            NameClaim organization = claims.Peek("contoso")!;
            NameClaim brand = claims.Peek("fourthcoffee")!;
            List<string> hostTenants = store.RetrieveAll<HostData>().Select(host => host.TenantId).Distinct().ToList();
            return new ReclaimOutcome(withoutCorrects, plan, applied, oldTenant, organization, brand, hostTenants, profiles.FindOrganizationByHandle("contoso")?.Name);
        })
        .TheTest
        .ShouldPass<ReclaimOutcome>((because, outcome) =>
        {
            because.ItsTrue($"without --corrects the held name is refused, saying how to take it back ({outcome.WithoutCorrects})", outcome.WithoutCorrects.StartsWith("OnboardingRefusedException: contoso is held for this customer since ", StringComparison.Ordinal) && outcome.WithoutCorrects.EndsWith("Apply with --corrects contoso@dev to take it back with a new tenant id.", StringComparison.Ordinal));
            because.ItsTrue($"the plan says which order each name is held for and since when ({string.Join(" | ", outcome.Plan)})", outcome.Plan.Count == 2 && outcome.Plan.All(line => line.Contains("held for contoso@dev since ", StringComparison.Ordinal)));
            because.ItsTrue($"with --corrects the corrected order applies ({outcome.Applied.Failure ?? "finished"})", outcome.Applied.Finished);
            because.ItsTrue("both names are claimed again with one new tenant", outcome.Organization.State == NameClaimState.Claimed && outcome.Brand.State == NameClaimState.Claimed && outcome.Organization.TenantId != outcome.OldTenant && outcome.Brand.TenantId == outcome.Organization.TenantId);
            because.ItsTrue("contoso keeps its published mark", outcome.Organization.Marks.Single().Mark == NameMark.Published);
            because.ItsTrue($"the hosts and the organization are the corrected ones ({outcome.OrganizationName})", outcome.HostTenants.SequenceEqual(new[] { outcome.Organization.TenantId }) && outcome.OrganizationName == "Contoso Ltd");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MoveAHeldBrandToACorrectedHandleAndNeverTouchAnotherCustomersClaim()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(MoveAHeldBrandToACorrectedHandleAndNeverTouchAnotherCustomersClaim));

        When.A<ClaimFlowShould>("undoes contoso, applies northwind with fourthcoffee correcting contoso@dev, then undoes contoso again", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            run.Undo(ContosoWithBrand.Key, "owner");
            OnboardingOrder northwind = ContosoWithBrand with { OrganizationHandle = "northwind", Name = "Northwind", Corrects = "contoso@dev" };
            OnboardingResult applied = run.Apply(northwind, "owner");
            NameClaim brandAfterMove = claims.Peek("fourthcoffee")!;
            claims.Calls.Clear();
            OnboardingResult again = run.Undo(ContosoWithBrand.Key, "owner");
            OnboardingOrder stranger = ContosoWithBrand with { OrganizationHandle = "litware", Name = "Litware", Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee" } } };
            string strangerTakes = OnboardingStores.Catch(() => run.Plan(stranger with { Corrects = "contoso@dev" }));
            return new MoveOutcome(applied, brandAfterMove, claims.Peek("northwind")!.TenantId, again, claims.Calls.Where(call => !call.StartsWith("Owner", StringComparison.Ordinal)).ToList(), claims.Peek("fourthcoffee")!, claims.Peek("contoso")!.State, strangerTakes);
        })
        .TheTest
        .ShouldPass<MoveOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the corrected handle applies ({outcome.Applied.Failure ?? "finished"})", outcome.Applied.Finished);
            because.ItsTrue("fourthcoffee moved to northwind's tenant and order", outcome.BrandAfterMove.TenantId == outcome.NorthwindTenant && outcome.BrandAfterMove.OrderKey == "northwind@dev" && outcome.BrandAfterMove.State == NameClaimState.Claimed);
            because.ItsTrue($"undoing contoso again does nothing ({string.Join(",", outcome.Again.Done)})", outcome.Again.Finished && outcome.Again.Done.Count == 0);
            because.ItsTrue($"and makes no claim change ({string.Join(", ", outcome.Calls)})", outcome.Calls.Count == 0);
            because.ItsTrue("fourthcoffee stays northwind's and contoso stays held", outcome.BrandNow.OrderKey == "northwind@dev" && outcome.BrandNow.State == NameClaimState.Claimed && outcome.ContosoState == NameClaimState.Held);
            because.ItsTrue($"a later order can't take northwind's brand, even naming the old order ({outcome.StrangerTakes})", outcome.StrangerTakes == "OnboardingRefusedException: The name fourthcoffee is already taken.");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseARetiredHandleUpFrontWithTodaysProfileStore()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseARetiredHandleUpFrontWithTodaysProfileStore));

        When.A<ClaimFlowShould>("undoes contoso on today's profile store, which retires the handle, then plans the correction", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(Contoso, "owner");
            run.Undo(Contoso.Key, "owner");
            int writes = claims.Writes;
            string corrected = OnboardingStores.Catch(() => run.Plan(Contoso with { Name = "Contoso Ltd", Corrects = "contoso@dev" }));
            return new RetiredOutcome(corrected, claims.Writes - writes);
        })
        .TheTest
        .ShouldPass<RetiredOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan refuses the retired handle up front ({outcome.Corrected})", outcome.Corrected == "OnboardingRefusedException: The handle contoso is retired.");
            because.ItsTrue("and changes no claim", outcome.ClaimWrites == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FailClosedWhenTheClaimStoreIsUnreachable()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FailClosedWhenTheClaimStoreIsUnreachable));

        When.A<ClaimFlowShould>("applies contoso while the claim store can't be reached, then undoes a run while it can't", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims { Unreachable = true };
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            string applied = OnboardingStores.Catch(() => run.Apply(Contoso, "owner"));
            bool nothingMade = profiles.FindOrganizationByHandle("contoso") is null && store.RetrieveAll<ListingAnswerData>().Count() == 0;

            OnboardingOrder northwind = Contoso with { OrganizationHandle = "northwind", Name = "Northwind" };
            claims.Unreachable = false;
            run.Apply(northwind, "owner");
            claims.Unreachable = true;
            string undo = OnboardingStores.Catch(() => run.Undo(northwind.Key, "owner"));
            return new UnreachableOutcome(applied, nothingMade, undo, profiles.FindOrganizationByHandle("northwind") is not null);
        })
        .TheTest
        .ShouldPass<UnreachableOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the order is refused before anything is written, never approved locally ({outcome.Applied})", outcome.Applied == "OnboardingRefusedException: The name claims couldn't say who owns contoso (the claim store didn't answer); nothing was written. Try again.");
            because.ItsTrue("so no organization or answer was made", outcome.NothingMade);
            because.ItsTrue($"an undo that can't confirm its claims is refused ({outcome.Undo})", outcome.Undo.StartsWith("OnboardingRefusedException: Nothing was undone.", StringComparison.Ordinal) && outcome.Undo.Contains("organization: the name claims didn't answer for northwind", StringComparison.Ordinal));
            because.ItsTrue("and removes nothing", outcome.NorthwindKept);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    /// <summary>A live check that runs an action the first time it's asked, as a racing write would, and answers no.</summary>
    private sealed class RacingLiveCheck : ILiveCheck
    {
        private Action? _race;

        public RacingLiveCheck(string source, Action race)
        {
            Source = source;
            _race = race;
        }

        public string Source { get; }

        public LiveAnswer Check(LiveCheckSubject subject)
        {
            Action? race = _race;
            _race = null;
            race?.Invoke();
            return LiveAnswer.No;
        }
    }

    private sealed record AdoptOutcome(List<string> ResumePlan, OnboardingResult Resumed, string ClaimTenant, string HostTenant, string? AnswerTenant, bool Registered, string NotOurs, string OtherOrder);

    private sealed record HoldOutcome(OnboardingResult Undone, NameClaim Organization, NameClaim Brand, List<string> Calls);

    private sealed record MemberOutcome(string Refused, int Holds, NameClaimState State, int Hosts, bool OrganizationKept);

    private sealed record RefusedHoldOutcome(string Refused, NameClaimState BrandState, NameClaim Organization, List<string> Calls, OnboardingUndoState? State, int Hosts, int Brands, bool OrganizationKept);

    private sealed record SecondCheckOutcome(string Refused, int BillingCalls, List<string> Calls, NameClaimState OrganizationState, NameClaimState BrandState, int Hosts, bool OrganizationKept, bool AskedAboutTenant);

    private sealed record CrashOutcome(OnboardingResult Applied, NameClaimState OrganizationState, NameClaimState BrandState, bool SameTenant, OnboardingUndoState? State);

    private sealed record ReclaimOutcome(string WithoutCorrects, List<string> Plan, OnboardingResult Applied, string OldTenant, NameClaim Organization, NameClaim Brand, List<string> HostTenants, string? OrganizationName);

    private sealed record MoveOutcome(OnboardingResult Applied, NameClaim BrandAfterMove, string NorthwindTenant, OnboardingResult Again, List<string> Calls, NameClaim BrandNow, NameClaimState ContosoState, string StrangerTakes);

    private sealed record RetiredOutcome(string Corrected, int ClaimWrites);

    private sealed record UnreachableOutcome(string Applied, bool NothingMade, string Undo, bool NorthwindKept);
}
