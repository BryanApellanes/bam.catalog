using Bam.Data.Objects;
using Bam.Protocol.Claims;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// Undo after an apply that stopped anywhere, a second undo of a corrected order, and what plan and apply say while an
/// undo is unfinished (bam.catalog#7 review round 1). Each step records what it's about to make before it makes it,
/// and undo starts from the claim store: it acts only on names the store shows as this order's, and finishes only the
/// names it holds itself.
/// </summary>
[UnitTestMenu("Interrupted run Should", Selector = "interrupted")]
public class InterruptedRunShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Full = OnboardingStores.Contoso with
    {
        Applications = new[] { "identity", "site-host" },
        Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } },
        CustomerDomains = new[] { new OnboardingCustomerDomain("www.contoso.com", "site-host") },
    };

    private static readonly OnboardingOrder TwoBrands = OnboardingStores.Contoso with
    {
        Brands = new[]
        {
            new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } },
            new OnboardingBrand { Handle = "roasters", Name = "Fourth Coffee Roasters", Applications = new[] { "identity" } },
        },
    };

    private static readonly OnboardingOrder ContosoWithBrand = OnboardingStores.Contoso with { Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } } };

    [UnitTest]
    public void UndoAnApplyThatStoppedAfterAnyWrite()
    {
        When.A<InterruptedRunShould>("stops contoso's apply after each ledger write in turn (organization, brands, hosts), then undoes, then applies a corrected order", () => this, _ =>
        {
            // How many ledger writes a whole apply makes: every store write sits between two of them.
            ObjectDataRepository counting = OnboardingStores.Create(nameof(UndoAnApplyThatStoppedAfterAnyWrite) + "-count");
            DyingLedger counter = new DyingLedger(new RepositoryOnboardingLedger(counting), -1);
            OnboardingResult whole = OnboardingStores.Run(new MemoryOrganizations(), counting, new MemoryNameClaims(), new MemoryTenantOccupancy(), counter, OnboardingLiveSources.None).Apply(Full, "owner");
            int writes = counter.Attempts;

            List<string> lines = new List<string>();
            for (int allowed = 0; allowed < writes; allowed++)
            {
                ObjectDataRepository store = OnboardingStores.Create(nameof(UndoAnApplyThatStoppedAfterAnyWrite) + "-" + allowed);
                MemoryOrganizations profiles = new MemoryOrganizations();
                MemoryNameClaims claims = new MemoryNameClaims();
                MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
                DyingLedger dying = new DyingLedger(new RepositoryOnboardingLedger(store), allowed);
                string stopped = OnboardingStores.Catch(() => OnboardingStores.Run(profiles, store, claims, occupancy, dying, OnboardingLiveSources.None).Apply(Full, "owner"));
                int madeBeforeUndo = Rows(store) + (profiles.FindOrganizationByHandle("contoso") is null ? 0 : 1);

                // The process comes back: a new run over the same stores.
                OnboardingRun run = OnboardingStores.Run(profiles, store, claims, occupancy);
                string undo = Describe(() => run.Undo(Full.Key, "owner"));
                string left = $"{Rows(store)} rows, organization {(profiles.FindOrganizationByHandle("contoso") is null ? "gone" : "kept")}, contoso {Claim(claims, "contoso")}, fourthcoffee {Claim(claims, "fourthcoffee")}";
                OnboardingOrder corrected = Full with { Name = "Contoso Ltd", Corrects = Full.Key };
                string reapplied = Describe(() => run.Apply(corrected, "owner"));
                NameClaim? now = claims.Peek("contoso");
                bool correctedTenant = now is not null && store.RetrieveAll<HostData>().All(host => host.TenantId == now.TenantId) && profiles.FindOrganizationByHandle("contoso")?.Name == "Contoso Ltd";
                lines.Add($"stop after {allowed} ({(stopped.StartsWith("ProcessStoppedException", StringComparison.Ordinal) ? "stopped" : stopped)}, {madeBeforeUndo} made) | undo {undo} | {left} | corrected {reapplied}, new tenant everywhere {correctedTenant}");
            }
            return new StopOutcome(whole.Finished, writes, lines);
        })
        .TheTest
        .ShouldPass<StopOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the whole apply finishes and makes its ledger writes ({outcome.Writes})", outcome.WholeFinished && outcome.Writes > 15);
            because.ItsTrue("every stop point was tried", outcome.Lines.Count == outcome.Writes);
            foreach (string line in outcome.Lines)
            {
                because.ItsTrue($"the run stopped there ({line})", line.Contains("(stopped,", StringComparison.Ordinal));
                because.ItsTrue($"undo finishes, or nothing was recorded to undo ({line})", line.Contains("| undo finished |", StringComparison.Ordinal) || line.Contains("| undo refused: Nothing has been applied for contoso@dev. |", StringComparison.Ordinal));
                because.ItsTrue($"nothing the run made is left, and every claim it made is held with its undo finished ({line})",
                    line.Contains("| 0 rows, organization gone, contoso none-or-finished, fourthcoffee none-or-finished |", StringComparison.Ordinal));
                because.ItsTrue($"and a corrected order works, with a new tenant ({line})", line.EndsWith("| corrected finished, new tenant everywhere True", StringComparison.Ordinal));
            }
            because.ItsTrue("some stops left something to undo", outcome.Lines.Any(line => !line.Contains(", 0 made)", StringComparison.Ordinal)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishASecondUndoOfACorrectedOrder()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FinishASecondUndoOfACorrectedOrder));

        When.A<InterruptedRunShould>("applies contoso with fourthcoffee, undoes, applies a corrected order that stops at the organization step, undoes (stopping once), then applies another correction", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            run.Undo(ContosoWithBrand.Key, "owner");
            string firstUndo = claims.UndoOf("fourthcoffee")!.UndoId;

            OnboardingOrder corrected = ContosoWithBrand with { Name = "Contoso Ltd", Corrects = ContosoWithBrand.Key };
            claims.CrashAfter("Reclaim contoso");
            OnboardingResult stoppedAtOrganization = run.Apply(corrected, "owner");
            List<string> records = new RepositoryOnboardingLedger(store).Find(ContosoWithBrand.Key).Select(record => $"{record.Step} {record.Status}").OrderBy(line => line, StringComparer.Ordinal).ToList();

            claims.Calls.Clear();
            claims.CrashAfter("BeginUndoRemoval contoso");
            string crashed = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            OnboardingResult second = run.Undo(ContosoWithBrand.Key, "owner");
            List<string> finishes = claims.Calls.Where(call => call.StartsWith("FinishUndo", StringComparison.Ordinal) || call.StartsWith("BeginUndoRemoval", StringComparison.Ordinal) || call.StartsWith("Hold", StringComparison.Ordinal)).Distinct().ToList();
            OnboardingUndoState? afterSecond = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)?.UndoState;

            string brandUndo = BrandUndo(firstUndo, claims);
            bool brandKeepsFirstUndo = claims.UndoOf("fourthcoffee")?.UndoId == firstUndo && claims.UndoOf("fourthcoffee")?.Finished == true;
            OnboardingResult further = run.Apply(ContosoWithBrand with { Name = "Contoso Limited", Corrects = ContosoWithBrand.Key }, "owner");
            return new SecondUndoOutcome(stoppedAtOrganization, records, crashed, second, finishes, afterSecond, brandUndo, brandKeepsFirstUndo, further, claims.Peek("contoso")!.State, claims.Peek("fourthcoffee")!.State, profiles.FindOrganizationByHandle("contoso")?.Name);
        })
        .TheTest
        .ShouldPass<SecondUndoOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the corrected order stopped at the organization step ({outcome.StoppedAtOrganization.FailedStep})", outcome.StoppedAtOrganization.FailedStep == "organization");
            because.ItsTrue($"and the old order's step records were cleared when it started ({string.Join(", ", outcome.Records)})", outcome.Records.SequenceEqual(new[] { "organization Failed" }));
            because.ItsTrue($"the second undo stopped once ({outcome.Crashed})", outcome.Crashed.StartsWith("InvalidOperationException: The run died after BeginUndoRemoval contoso", StringComparison.Ordinal));
            because.ItsTrue($"and the rerun finished it ({outcome.Second.Failure ?? "finished"}, ledger {outcome.AfterSecond})", outcome.Second.Finished && outcome.AfterSecond == OnboardingUndoState.Undone);
            because.ItsTrue($"touching only contoso, the name it held ({string.Join(", ", outcome.Calls)})", outcome.Calls.SequenceEqual(new[] { "Hold contoso", "BeginUndoRemoval contoso", "FinishUndo contoso" }));
            because.ItsTrue($"never the brand the first undo finished ({outcome.BrandUndo})", outcome.BrandKeepsFirstUndo);
            because.ItsTrue($"a further correction is accepted ({outcome.Further.Failure ?? "finished"})", outcome.Further.Finished && outcome.ContosoState == NameClaimState.Claimed && outcome.BrandState == NameClaimState.Claimed && outcome.OrganizationName == "Contoso Limited");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishOnlyTheNamesThisUndoHoldsWhenACorrectionStoppedBetweenBrands()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FinishOnlyTheNamesThisUndoHoldsWhenACorrectionStoppedBetweenBrands));

        When.A<InterruptedRunShould>("applies contoso with two brands, undoes, applies a correction that stops after taking back the first brand and before the second, then undoes", () => this, _ =>
        {
            OnboardingOrder twoBrands = OnboardingStores.Contoso with
            {
                Brands = new[]
                {
                    new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } },
                    new OnboardingBrand { Handle = "fourthcoffeeroasters", Name = "Fourth Coffee Roasters", Applications = new[] { "identity" } },
                },
            };
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(twoBrands, "owner");
            run.Undo(twoBrands.Key, "owner");
            string firstUndo = claims.UndoOf("fourthcoffeeroasters")!.UndoId;

            OnboardingOrder corrected = twoBrands with { Name = "Contoso Ltd", Corrects = twoBrands.Key };
            claims.CrashBefore("Reclaim fourthcoffeeroasters");
            OnboardingResult stopped = run.Apply(corrected, "owner");
            string reclaimed = $"fourthcoffee {claims.Peek("fourthcoffee")!.State}, fourthcoffeeroasters {claims.Peek("fourthcoffeeroasters")!.State}";
            List<string> brandRecord = new RepositoryOnboardingLedger(store).Find(twoBrands.Key, "brands")?.Created.ToList() ?? new List<string>();

            claims.Calls.Clear();
            OnboardingResult undone = run.Undo(twoBrands.Key, "owner");
            List<string> roastersCalls = claims.Calls.Where(call => call.EndsWith(" fourthcoffeeroasters", StringComparison.Ordinal) && !call.StartsWith("Owner", StringComparison.Ordinal)).ToList();
            NameUndo? roastersUndo = claims.UndoOf("fourthcoffeeroasters");
            return new BetweenBrandsOutcome(stopped, reclaimed, brandRecord, undone, roastersCalls, roastersUndo?.UndoId == firstUndo && roastersUndo.Finished,
                new RepositoryOnboardingLedger(store).FindOrder(twoBrands.Key)?.UndoState, store.RetrieveAll<BrandData>().Count());
        })
        .TheTest
        .ShouldPass<BetweenBrandsOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the correction stopped at the brands step ({outcome.Stopped.FailedStep}: {outcome.Stopped.Failure})", outcome.Stopped.FailedStep == "brands");
            because.ItsTrue($"having taken back only the first brand ({outcome.Reclaimed})", outcome.Reclaimed == "fourthcoffee Claimed, fourthcoffeeroasters Held");
            because.ItsTrue($"while its record names both, as it meant to take both ({string.Join(", ", outcome.BrandRecord)})", outcome.BrandRecord.Contains("claim:fourthcoffee") && outcome.BrandRecord.Contains("claim:fourthcoffeeroasters"));
            because.ItsTrue($"the undo finishes ({outcome.Undone.Failure ?? "finished"}, ledger {outcome.State})", outcome.Undone.Finished && outcome.State == OnboardingUndoState.Undone);
            because.ItsTrue($"without touching the brand the first undo still holds ({string.Join(", ", outcome.RoastersCalls)})", outcome.RoastersCalls.Count == 0 && outcome.RoastersKeepsFirstUndo);
            because.ItsTrue($"and nothing is left ({outcome.Brands} brands)", outcome.Brands == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SayFinishTheUndoFirstWhileItIsUnfinished()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(SayFinishTheUndoFirstWhileItIsUnfinished));
        ObjectDataRepository holdingStore = OnboardingStores.Create(nameof(SayFinishTheUndoFirstWhileItIsUnfinished) + "-holding");

        When.A<InterruptedRunShould>("stops contoso's undo after it finished contoso but not fourthcoffee, then plans and applies corrections; and plans while another undo is holding", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            claims.CrashAfter("FinishUndo contoso");
            OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            OnboardingUndoState state = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoState;
            int writes = claims.Writes;

            OnboardingOrder sameKey = ContosoWithBrand with { Name = "Contoso Ltd", Corrects = ContosoWithBrand.Key };
            string sameKeyPlan = OnboardingStores.Catch(() => run.Plan(sameKey));
            string sameKeyApply = OnboardingStores.Catch(() => run.Apply(sameKey, "owner"));
            OnboardingOrder otherKey = ContosoWithBrand with { OrganizationHandle = "fabrikam", Name = "Fabrikam", Corrects = ContosoWithBrand.Key };
            string otherKeyApply = OnboardingStores.Catch(() => run.Apply(otherKey, "owner"));
            bool nothingWritten = claims.Writes == writes && profiles.FindOrganizationByHandle("fabrikam") is null && new RepositoryOnboardingLedger(store).FindOrder(otherKey.Key) is null;
            List<string> unchangedPlanNotes = run.Plan(ContosoWithBrand).Notes.ToList();

            MemoryNameClaims holdingClaims = new MemoryNameClaims();
            OnboardingRun holdingRun = OnboardingStores.Run(new MemoryOrganizations(), holdingStore, holdingClaims);
            holdingRun.Apply(ContosoWithBrand, "owner");
            holdingClaims.CrashAfter("Hold contoso");
            OnboardingStores.Catch(() => holdingRun.Undo(ContosoWithBrand.Key, "owner"));
            List<string> holdingPlanNotes = holdingRun.Plan(ContosoWithBrand).Notes.ToList();
            return new UnfinishedOutcome(state, sameKeyPlan, sameKeyApply, otherKeyApply, nothingWritten, unchangedPlanNotes, holdingPlanNotes);
        })
        .TheTest
        .ShouldPass<UnfinishedOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the undo stopped after it began removing ({outcome.State})", outcome.State == OnboardingUndoState.Removing);
            because.ItsTrue($"a corrected order with the same key is told to finish the undo first, by plan and apply ({outcome.SameKeyPlan}; {outcome.SameKeyApply})",
                outcome.SameKeyPlan == "OnboardingRefusedException: " + OnboardingRun.UnfinishedUndoRefusal && outcome.SameKeyApply == outcome.SameKeyPlan);
            because.ItsTrue($"a correction under another key is refused at preview, before anything is written ({outcome.OtherKeyApply})",
                outcome.OtherKeyApply == "OnboardingRefusedException: fourthcoffee is held for contoso@dev by an undo that hasn't finished. Finish the undo first: run undo contoso@dev again." && outcome.NothingWritten);
            because.ItsTrue($"plan for the unchanged order says an undo is under way ({string.Join(" | ", outcome.UnchangedPlanNotes)})", outcome.UnchangedPlanNotes.SequenceEqual(new[] { "An undo of contoso@dev is under way and has begun removing. Run undo again to finish it; apply is refused until then." }));
            because.ItsTrue($"and so it does while an undo holds the names ({string.Join(" | ", outcome.HoldingPlanNotes)})", outcome.HoldingPlanNotes.SequenceEqual(new[] { "An undo of contoso@dev is under way: it stopped while holding the names, before removing anything. Apply gives them back; undo carries on." }));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ListTheCustomerDomainBlocksToRemove()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(ListTheCustomerDomainBlocksToRemove));

        When.A<InterruptedRunShould>("onboards contoso with www.contoso.com on site-host, then undoes", () => this, _ =>
        {
            OnboardingRun run = OnboardingStores.Run(new MemoryOrganizations(), store, new MemoryNameClaims());
            OnboardingOrder order = OnboardingStores.Contoso with { Applications = new[] { "identity", "site-host" }, CustomerDomains = new[] { new OnboardingCustomerDomain("www.contoso.com", "site-host") } };
            run.Apply(order, "owner");
            return run.Undo(order.Key, "owner");
        })
        .TheTest
        .ShouldPass<OnboardingResult>((because, undone) =>
        {
            because.ItsTrue($"the undo finished ({undone.Failure ?? "finished"})", undone.Finished);
            because.ItsTrue($"and names the customer-domain block the release step must remove ({string.Join(" | ", undone.Notes)})", undone.Notes.Contains("www.contoso.com: the release step must remove its customer-domain block, if one was added."));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void UndoUnderTheTenantTheClaimHoldsAfterALateClaimLanded()
    {
        When.A<InterruptedRunShould>("contoso's first claim goes unanswered and lands during the second attempt; a third attempt finishes, or stops after each ledger write in turn; then undo, then a corrected order", () => this, _ =>
        {
            LateClaim count = StartWithALateClaim(nameof(UndoUnderTheTenantTheClaimHoldsAfterALateClaimLanded) + "-count");
            DyingLedger counter = new DyingLedger(new RepositoryOnboardingLedger(count.Store), -1);
            OnboardingResult whole = OnboardingStores.Run(count.Profiles, count.Store, count.Claims, new MemoryTenantOccupancy(), counter, OnboardingLiveSources.None).Apply(Full, "owner");
            int writes = counter.Attempts;

            List<string> lines = new List<string>();
            for (int allowed = 0; allowed <= writes; allowed++)
            {
                LateClaim late = StartWithALateClaim(nameof(UndoUnderTheTenantTheClaimHoldsAfterALateClaimLanded) + "-" + allowed);
                string landed = late.Claims.Peek("contoso")?.TenantId ?? "none";
                List<string> recorded = OnboardingCreated.Values(new RepositoryOnboardingLedger(late.Store).Find(Full.Key, "organization")?.Created ?? Array.Empty<string>(), OnboardingCreated.TenantPrefix).Distinct().ToList();

                // The third attempt: allowed == writes lets every write through, so it finishes.
                MemoryTenantOccupancy occupancy = new MemoryTenantOccupancy();
                DyingLedger dying = new DyingLedger(new RepositoryOnboardingLedger(late.Store), allowed == writes ? -1 : allowed);
                string third = Describe(() => OnboardingStores.Run(late.Profiles, late.Store, late.Claims, occupancy, dying, OnboardingLiveSources.None).Apply(Full, "owner"));

                OnboardingRun run = OnboardingStores.Run(late.Profiles, late.Store, late.Claims, occupancy);
                occupancy.ReadIds.Clear();
                string undo = Describe(() => run.Undo(Full.Key, "owner"));
                NameClaim? held = late.Claims.Peek("contoso");
                bool underLanded = held is not null && held.TenantId == landed;
                bool occupancyReadLanded = occupancy.ReadIds.Count > 0 && occupancy.ReadIds.All(id => id == landed);
                string left = $"{Rows(late.Store)} rows, organization {(late.Profiles.FindOrganizationByHandle("contoso") is null ? "gone" : "kept")}, fourthcoffee {Claim(late.Claims, "fourthcoffee")}";

                OnboardingOrder corrected = Full with { Name = "Contoso Ltd", Corrects = Full.Key };
                string reapplied = Describe(() => run.Apply(corrected, "owner"));
                NameClaim? now = late.Claims.Peek("contoso");
                List<HostData> hosts = late.Store.RetrieveAll<HostData>().ToList();
                bool newTenant = now is not null && now.State == NameClaimState.Claimed && now.TenantId != landed && !recorded.Contains(now.TenantId) && hosts.Count > 0 && hosts.All(host => host.TenantId == now.TenantId);
                lines.Add($"stop after {(allowed == writes ? "none" : allowed.ToString())} ({third}) | recorded {recorded.Count} tenants, the landed one among them {recorded.Contains(landed)} | undo {undo} | contoso {held?.State} {held?.Undo?.Stage}, under the landed tenant {underLanded}, occupancy read only it {occupancyReadLanded} | {left} | corrected {reapplied}, new tenant {newTenant}");
            }
            return new LateClaimOutcome(count.First, count.Second, whole, writes, lines);
        })
        .TheTest
        .ShouldPass<LateClaimOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the first attempt stopped on the unanswered claim ({outcome.First.FailedStep}: {outcome.First.Failure})", outcome.First.FailedStep == "organization" && (outcome.First.Failure ?? string.Empty).Contains("didn't answer", StringComparison.Ordinal));
            because.ItsTrue($"the second was refused because the first claim landed under it ({outcome.Second.FailedStep}: {outcome.Second.Failure})", outcome.Second.FailedStep == "organization" && (outcome.Second.Failure ?? string.Empty).Contains("already claimed", StringComparison.Ordinal));
            because.ItsTrue($"and the third, adopting the landed claim, finishes ({outcome.Whole.Failure ?? "finished"}, {outcome.Writes} writes)", outcome.Whole.Finished && outcome.Writes > 5);
            because.ItsTrue("every stop point, and no stop, was tried", outcome.Lines.Count == outcome.Writes + 1);
            foreach (string line in outcome.Lines)
            {
                because.ItsTrue($"the organization step recorded both tenant ids, the landed one included ({line})", line.Contains("| recorded 2 tenants, the landed one among them True |", StringComparison.Ordinal));
                because.ItsTrue($"undo finishes ({line})", line.Contains("| undo finished |", StringComparison.Ordinal));
                because.ItsTrue($"leaving contoso held with its undo finished, under the tenant the claim holds, which is the one the occupancy check read ({line})", line.Contains("| contoso Held Finished, under the landed tenant True, occupancy read only it True |", StringComparison.Ordinal));
                because.ItsTrue($"and nothing else ({line})", line.Contains("| 0 rows, organization gone, fourthcoffee none-or-finished |", StringComparison.Ordinal));
                because.ItsTrue($"a corrected order gets a new tenant id ({line})", line.EndsWith("| corrected finished, new tenant True", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseUndoWhenTheClaimNamesThisOrderWithATenantItNeverRecorded()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(RefuseUndoWhenTheClaimNamesThisOrderWithATenantItNeverRecorded));

        When.A<InterruptedRunShould>("applies contoso, then the claim store comes to name contoso@dev with a tenant id no step recorded, then undoes", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(ContosoWithBrand, "owner");
            NameClaim before = claims.Peek("contoso")!;
            claims.Put(before with { TenantId = TenantIds.New() });
            int writes = claims.Writes;
            string undo = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            return new UnrecordedTenantOutcome(undo, claims.Writes == writes, new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoState, store.RetrieveAll<BrandData>().Count());
        })
        .TheTest
        .ShouldPass<UnrecordedTenantOutcome>((because, outcome) =>
        {
            because.ItsTrue($"undo is refused, saying why ({outcome.Undo})", outcome.Undo.StartsWith("OnboardingRefusedException: Nothing was undone.", StringComparison.Ordinal) && outcome.Undo.Contains("names this order with a tenant id it never recorded", StringComparison.Ordinal));
            because.ItsTrue($"holding nothing and removing nothing (ledger {outcome.State}, {outcome.Brands} brands)", outcome.NothingHeld && outcome.State == OnboardingUndoState.None && outcome.Brands == 2);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ResumeAnOwnDomainApplyThatStoppedAfterAnyWrite()
    {
        When.A<InterruptedRunShould>("stops the apply of contoso with www.contoso.com after each ledger write in turn, then applies the same order again", () => this, _ =>
        {
            ObjectDataRepository counting = OnboardingStores.Create(nameof(ResumeAnOwnDomainApplyThatStoppedAfterAnyWrite) + "-count");
            DyingLedger counter = new DyingLedger(new RepositoryOnboardingLedger(counting), -1);
            OnboardingStores.Run(new MemoryOrganizations(), counting, new MemoryNameClaims(), new MemoryTenantOccupancy(), counter, OnboardingLiveSources.None).Apply(Full, "owner");
            int writes = counter.Attempts;
            string expected = Made(counting, null);

            List<string> lines = new List<string>();
            for (int allowed = 0; allowed < writes; allowed++)
            {
                ObjectDataRepository store = OnboardingStores.Create(nameof(ResumeAnOwnDomainApplyThatStoppedAfterAnyWrite) + "-" + allowed);
                MemoryOrganizations profiles = new MemoryOrganizations();
                MemoryNameClaims claims = new MemoryNameClaims();
                DyingLedger dying = new DyingLedger(new RepositoryOnboardingLedger(store), allowed);
                string stopped = OnboardingStores.Catch(() => OnboardingStores.Run(profiles, store, claims, new MemoryTenantOccupancy(), dying, OnboardingLiveSources.None).Apply(Full, "owner"));

                OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
                string plan = OnboardingStores.Catch(() => run.Plan(Full));
                string resumed = Describe(() => run.Apply(Full, "owner"));
                NameClaim? claim = claims.Peek("contoso");
                string statuses = string.Join(",", run.Status(Full.Key).Steps.Select(record => record.Status));
                lines.Add($"stop after {allowed} ({(stopped.StartsWith("ProcessStoppedException", StringComparison.Ordinal) ? "stopped" : stopped)}) | plan {(plan == "no exception" ? "ok" : plan)} | resumed {resumed} | {statuses} | made {Made(store, claim?.TenantId)}, organization {(profiles.FindOrganizationByHandle("contoso") is null ? "missing" : "kept")}");
            }
            return new ResumeOutcome(writes, expected, lines);
        })
        .TheTest
        .ShouldPass<ResumeOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the whole apply makes its ledger writes ({outcome.Writes}) and its rows ({outcome.Expected})", outcome.Writes > 15 && outcome.Expected.Contains("1 proofs", StringComparison.Ordinal));
            because.ItsTrue("every stop point was tried", outcome.Lines.Count == outcome.Writes);
            foreach (string line in outcome.Lines)
            {
                because.ItsTrue($"the run stopped there ({line})", line.Contains("(stopped)", StringComparison.Ordinal));
                because.ItsTrue($"plan accepts the order ({line})", line.Contains("| plan ok |", StringComparison.Ordinal));
                because.ItsTrue($"and the resumed apply finishes every step ({line})", line.Contains("| resumed finished | Applied,Applied,Applied |", StringComparison.Ordinal));
                because.ItsTrue($"making what a whole apply makes, under the claim's tenant ({line})", line.EndsWith($"| made {outcome.Expected} under the claim's tenant, organization kept", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameEveryBlockAndHeldNameWhenAStoppedUndoIsRerun()
    {
        When.A<InterruptedRunShould>("applies contoso with www.contoso.com, stops its undo after each ledger write in turn, then runs undo again", () => this, _ =>
        {
            ObjectDataRepository counting = OnboardingStores.Create(nameof(NameEveryBlockAndHeldNameWhenAStoppedUndoIsRerun) + "-count");
            MemoryOrganizations countingProfiles = new MemoryOrganizations();
            MemoryNameClaims countingClaims = new MemoryNameClaims();
            OnboardingStores.Run(countingProfiles, counting, countingClaims).Apply(Full, "owner");
            DyingLedger counter = new DyingLedger(new RepositoryOnboardingLedger(counting), -1);
            OnboardingStores.Run(countingProfiles, counting, countingClaims, new MemoryTenantOccupancy(), counter, OnboardingLiveSources.None).Undo(Full.Key, "owner");
            int writes = counter.Attempts;

            List<string> lines = new List<string>();
            for (int allowed = 0; allowed < writes; allowed++)
            {
                ObjectDataRepository store = OnboardingStores.Create(nameof(NameEveryBlockAndHeldNameWhenAStoppedUndoIsRerun) + "-" + allowed);
                MemoryOrganizations profiles = new MemoryOrganizations();
                MemoryNameClaims claims = new MemoryNameClaims();
                OnboardingStores.Run(profiles, store, claims).Apply(Full, "owner");
                DyingLedger dying = new DyingLedger(new RepositoryOnboardingLedger(store), allowed);
                Describe(() => OnboardingStores.Run(profiles, store, claims, new MemoryTenantOccupancy(), dying, OnboardingLiveSources.None).Undo(Full.Key, "owner"));
                OnboardingStepStatus? hosts = new RepositoryOnboardingLedger(store).Find(Full.Key, "hosts")?.Status;

                OnboardingResult rerun = OnboardingStores.Run(profiles, store, claims).Undo(Full.Key, "owner");
                lines.Add($"stop after {allowed} (hosts {hosts}) | rerun {(rerun.Finished ? "finished" : rerun.Failure)} | notes {string.Join(" | ", rerun.Notes)}");
            }
            return new RerunNotesOutcome(writes, lines);
        })
        .TheTest
        .ShouldPass<RerunNotesOutcome>((because, outcome) =>
        {
            because.ItsTrue("every stop point was tried", outcome.Writes > 3 && outcome.Lines.Count == outcome.Writes);
            because.ItsTrue("one stop came right after the hosts step was recorded as undone", outcome.Lines.Any(line => line.Contains("(hosts Undone)", StringComparison.Ordinal)));
            foreach (string line in outcome.Lines)
            {
                because.ItsTrue($"the rerun finishes ({line})", line.Contains("| rerun finished |", StringComparison.Ordinal));
                because.ItsTrue($"and names the customer-domain block ({line})", line.Contains("www.contoso.com: the release step must remove its customer-domain block, if one was added.", StringComparison.Ordinal));
                because.ItsTrue($"and every held name ({line})", line.Contains("contoso: held for this customer.", StringComparison.Ordinal) && line.Contains("fourthcoffee: held for this customer.", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void TakeBackNamesHeldForItsOwnKeyAndTheOrderItCorrects()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(TakeBackNamesHeldForItsOwnKeyAndTheOrderItCorrects));

        When.A<InterruptedRunShould>("applies contso with fourthcoffee and undoes it; applies contoso correcting contso@dev, which stops before taking back fourthcoffee, and undoes that; then applies the correction again", () => this, _ =>
        {
            OnboardingOrder contso = ContosoWithBrand with { OrganizationHandle = "contso", Name = "Contso" };
            OnboardingOrder contoso = ContosoWithBrand with { Corrects = contso.Key };
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(contso, "owner");
            run.Undo(contso.Key, "owner");

            claims.CrashBefore("Reclaim fourthcoffee");
            OnboardingResult stopped = run.Apply(contoso, "owner");
            OnboardingResult undone = run.Undo(contoso.Key, "owner");
            string between = $"contoso held for {claims.Peek("contoso")?.OrderKey}, fourthcoffee held for {claims.Peek("fourthcoffee")?.OrderKey}";

            string plan = OnboardingStores.Catch(() => run.Plan(contoso));
            string again = Describe(() => run.Apply(contoso, "owner"));
            NameClaim? organization = claims.Peek("contoso");
            NameClaim? brand = claims.Peek("fourthcoffee");
            return new OwnKeyOutcome(stopped, undone, between, plan, again, organization, brand);
        })
        .TheTest
        .ShouldPass<OwnKeyOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the first correction stopped at the brands step ({outcome.Stopped.FailedStep}: {outcome.Stopped.Failure})", outcome.Stopped.FailedStep == "brands");
            because.ItsTrue($"and its undo finished ({outcome.Undone.Failure ?? "finished"})", outcome.Undone.Finished);
            because.ItsTrue($"leaving one name held for each key ({outcome.Between})", outcome.Between == "contoso held for contoso@dev, fourthcoffee held for contso@dev");
            because.ItsTrue($"plan accepts the correction ({outcome.Plan})", outcome.Plan == "no exception");
            because.ItsTrue($"and apply takes both back ({outcome.Again})", outcome.Again == "finished");
            because.ItsTrue($"under one new tenant, for contoso@dev ({outcome.Organization}; {outcome.Brand})",
                outcome.Organization is not null && outcome.Brand is not null
                && outcome.Organization.State == NameClaimState.Claimed && outcome.Brand.State == NameClaimState.Claimed
                && outcome.Organization.OrderKey == "contoso@dev" && outcome.Brand.OrderKey == "contoso@dev"
                && outcome.Organization.TenantId == outcome.Brand.TenantId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishAnUndoThatStoppedBeginningRemovalWhenApplyRanNext()
    {
        When.A<InterruptedRunShould>("applies contoso with fourthcoffee and roasters, stops its undo at each BeginUndoRemoval call (unanswered, then crashed), then runs apply, undo and a corrected order", () => this, _ =>
        {
            List<string> lines = new List<string>();
            foreach (string name in new[] { "fourthcoffee", "roasters", "contoso" })
            {
                foreach (bool crashed in new[] { false, true })
                {
                    ObjectDataRepository store = OnboardingStores.Create(nameof(FinishAnUndoThatStoppedBeginningRemovalWhenApplyRanNext) + "-" + name + (crashed ? "-crashed" : "-unanswered"));
                    MemoryOrganizations profiles = new MemoryOrganizations();
                    MemoryNameClaims claims = new MemoryNameClaims();
                    OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
                    run.Apply(TwoBrands, "owner");
                    if (crashed)
                    {
                        claims.CrashBefore("BeginUndoRemoval " + name);
                    }
                    else
                    {
                        claims.UnansweredWrite = "BeginUndoRemoval " + name;
                    }
                    string first = Describe(() => run.Undo(TwoBrands.Key, "owner"));
                    claims.UnansweredWrite = null;
                    string apply = Describe(() => run.Apply(TwoBrands, "owner"));
                    OnboardingUndoState? afterApply = new RepositoryOnboardingLedger(store).FindOrder(TwoBrands.Key)?.UndoState;
                    string undo = Describe(() => run.Undo(TwoBrands.Key, "owner"));
                    string left = $"{Rows(store)} rows, organization {(profiles.FindOrganizationByHandle("contoso") is null ? "gone" : "kept")}, contoso {Claim(claims, "contoso")}, fourthcoffee {Claim(claims, "fourthcoffee")}, roasters {Claim(claims, "roasters")}";
                    string corrected = Describe(() => run.Apply(TwoBrands with { Name = "Contoso Ltd", Corrects = TwoBrands.Key }, "owner"));
                    lines.Add($"stop at {name} {(crashed ? "crashed" : "unanswered")} ({first}) | apply {apply}, ledger {afterApply} | undo {undo} | {left} | corrected {corrected}");
                }
            }
            return lines;
        })
        .TheTest
        .ShouldPass<List<string>>((because, lines) =>
        {
            because.ItsTrue("all six stops were tried", lines.Count == 6);
            because.ItsTrue("in some, apply found a name that had begun removing and left the ledger at removing", lines.Any(line => line.Contains(", ledger Removing |", StringComparison.Ordinal)));
            foreach (string line in lines)
            {
                because.ItsTrue($"the first undo stopped ({line})", !line.Contains("(finished)", StringComparison.Ordinal));
                because.ItsTrue($"the undo after apply finishes ({line})", line.Contains("| undo finished |", StringComparison.Ordinal));
                because.ItsTrue($"leaving nothing, every name held with its undo finished ({line})", line.Contains("| 0 rows, organization gone, contoso none-or-finished, fourthcoffee none-or-finished, roasters none-or-finished |", StringComparison.Ordinal));
                because.ItsTrue($"and a corrected order is accepted ({line})", line.EndsWith("| corrected finished", StringComparison.Ordinal));
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishTheReviewersSequenceWithNoCrash()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(FinishTheReviewersSequenceWithNoCrash));

        When.A<InterruptedRunShould>("applies contoso with fourthcoffee and roasters; undoes while the claim store doesn't answer for contoso's BeginUndoRemoval; applies as the message offered; undoes; then applies a corrected order", () => this, _ =>
        {
            MemoryOrganizations profiles = new MemoryOrganizations();
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
            run.Apply(TwoBrands, "owner");
            claims.UnansweredWrite = "BeginUndoRemoval contoso";
            string first = OnboardingStores.Catch(() => run.Undo(TwoBrands.Key, "owner"));
            string brandsBegun = $"fourthcoffee {claims.Peek("fourthcoffee")?.Undo?.Stage}, roasters {claims.Peek("roasters")?.Undo?.Stage}, contoso {claims.Peek("contoso")?.Undo?.Stage}";
            claims.UnansweredWrite = null;
            string apply = OnboardingStores.Catch(() => run.Apply(TwoBrands, "owner"));
            OnboardingUndoState afterApply = new RepositoryOnboardingLedger(store).FindOrder(TwoBrands.Key)!.UndoState;
            OnboardingResult undone = run.Undo(TwoBrands.Key, "owner");
            string left = $"{Rows(store)} rows, organization {(profiles.FindOrganizationByHandle("contoso") is null ? "gone" : "kept")}, contoso {Claim(claims, "contoso")}";
            OnboardingResult corrected = run.Apply(TwoBrands with { Name = "Contoso Ltd", Corrects = TwoBrands.Key }, "owner");
            return new ReviewerSequenceOutcome(first, brandsBegun, apply, afterApply, undone, left, corrected, profiles.FindOrganizationByHandle("contoso")?.Name);
        })
        .TheTest
        .ShouldPass<ReviewerSequenceOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the undo stops, telling only to run undo again ({outcome.First})",
                outcome.First == "OnboardingRefusedException: The undo of contoso@dev stopped: organization: the name claims didn't answer for contoso, so whether it was marked as removing is unknown. Nothing was removed; run undo again to carry on.");
            because.ItsTrue($"after the brands began removing ({outcome.BrandsBegun})", outcome.BrandsBegun == "fourthcoffee Removing, roasters Removing, contoso Holding");
            because.ItsTrue($"apply is refused and the ledger says removing ({outcome.Apply}, {outcome.AfterApply})", outcome.Apply == "OnboardingRefusedException: An undo of contoso@dev is unfinished. Run undo again to finish it." && outcome.AfterApply == OnboardingUndoState.Removing);
            because.ItsTrue($"the next undo finishes ({outcome.Undone.Failure ?? "finished"}; {outcome.Left})", outcome.Undone.Finished && outcome.Left == "0 rows, organization gone, contoso none-or-finished");
            because.ItsTrue($"and the corrected order is accepted ({outcome.Corrected.Failure ?? "finished"}, {outcome.OrganizationName})", outcome.Corrected.Finished && outcome.OrganizationName == "Contoso Ltd");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SayANameCouldntBeConfirmedInTheFinishingNotes()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(SayANameCouldntBeConfirmedInTheFinishingNotes));

        When.A<InterruptedRunShould>("applies contoso with fourthcoffee, then undoes while the claim store stops answering for contoso after the last FinishUndo", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            OnboardingRun run = OnboardingStores.Run(new MemoryOrganizations(), store, claims);
            run.Apply(ContosoWithBrand, "owner");
            claims.MuteOwnerAfter("FinishUndo fourthcoffee", "contoso");
            return run.Undo(ContosoWithBrand.Key, "owner");
        })
        .TheTest
        .ShouldPass<OnboardingResult>((because, undone) =>
        {
            because.ItsTrue($"the undo finished ({undone.Failure ?? "finished"})", undone.Finished);
            because.ItsTrue($"its notes say contoso couldn't be confirmed ({string.Join(" | ", undone.Notes)})", undone.Notes.Contains("contoso: the name claims didn't answer, so whether it's held for this customer couldn't be confirmed."));
            because.ItsTrue("and fourthcoffee is held", undone.Notes.Contains("fourthcoffee: held for this customer."));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameTheKeyANameIsHeldFor()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(NameTheKeyANameIsHeldFor));

        When.A<InterruptedRunShould>("applies contso with fourthcoffee and undoes it, then plans fabrikam with the brand fourthcoffee", () => this, _ =>
        {
            OnboardingOrder contso = ContosoWithBrand with { OrganizationHandle = "contso", Name = "Contso" };
            OnboardingRun run = OnboardingStores.Run(new MemoryOrganizations(), store, new MemoryNameClaims());
            run.Apply(contso, "owner");
            run.Undo(contso.Key, "owner");
            return OnboardingStores.Catch(() => run.Plan(ContosoWithBrand with { OrganizationHandle = "fabrikam", Name = "Fabrikam" }));
        })
        .TheTest
        .ShouldPass<string>((because, refused) =>
        {
            because.ItsTrue($"the refusal names the key the name is held for ({refused})", refused == "OnboardingRefusedException: fourthcoffee is held for another customer (contso@dev).");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    // contoso's first claim isn't answered and lands while the second attempt claims under a new tenant id, so the
    // second is refused and the organization step's record names both ids.
    private static LateClaim StartWithALateClaim(string name)
    {
        ObjectDataRepository store = OnboardingStores.Create(name);
        MemoryOrganizations profiles = new MemoryOrganizations();
        MemoryNameClaims claims = new MemoryNameClaims();
        OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
        claims.Defer("Claim contoso");
        OnboardingResult first = run.Apply(Full, "owner");
        claims.LandDeferredBefore("Claim contoso");
        OnboardingResult second = run.Apply(Full, "owner");
        return new LateClaim(store, profiles, claims, first, second);
    }

    // The rows a run made, and whether they all belong to tenantId (when given).
    private static string Made(ObjectDataRepository store, string? tenantId)
    {
        List<HostData> hosts = store.RetrieveAll<HostData>().ToList();
        List<BrandData> brands = store.RetrieveAll<BrandData>().ToList();
        List<DomainProofData> proofs = store.RetrieveAll<DomainProofData>().ToList();
        List<ListingAnswerData> answers = store.RetrieveAll<ListingAnswerData>().ToList();
        string counts = $"{hosts.Count} hosts, {brands.Count} brands, {proofs.Count} proofs, {answers.Count} answers";
        if (tenantId is null)
        {
            return counts;
        }
        bool ours = hosts.All(row => row.TenantId == tenantId) && brands.All(row => row.TenantId == tenantId) && proofs.All(row => row.TenantId == tenantId) && answers.All(row => row.TenantId == tenantId && row.Answer == nameof(OnboardingListing.Listed));
        return counts + (ours ? " under the claim's tenant" : " under another tenant");
    }

    private static string BrandUndo(string firstUndo, MemoryNameClaims claims)
    {
        NameUndo? now = claims.UndoOf("fourthcoffee");
        NameClaim? claim = claims.Peek("fourthcoffee");
        return $"first {firstUndo}, now {now?.ToString() ?? "none"}, claim {claim?.ToString() ?? "none"}";
    }

    private static int Rows(ObjectDataRepository store) =>
        store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count() + store.RetrieveAll<DomainProofData>().Count();

    // "none-or-finished" when the order holds no claim on the name, or holds it with its undo finished.
    private static string Claim(MemoryNameClaims claims, string name)
    {
        NameClaim? claim = claims.Peek(name);
        if (claim is null || (claim.State == NameClaimState.Held && claim.Undo?.Stage == NameUndoStage.Finished))
        {
            return "none-or-finished";
        }
        return claim.State.ToString().ToLowerInvariant() + (claim.Undo is null ? string.Empty : " " + claim.Undo.Stage);
    }

    private static string Describe(Func<OnboardingResult> run)
    {
        try
        {
            OnboardingResult result = run();
            return result.Finished ? "finished" : $"stopped at {result.FailedStep}: {result.Failure}";
        }
        catch (OnboardingRefusedException ex)
        {
            return "refused: " + ex.Message;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    private sealed record StopOutcome(bool WholeFinished, int Writes, List<string> Lines);

    private sealed record SecondUndoOutcome(OnboardingResult StoppedAtOrganization, List<string> Records, string Crashed, OnboardingResult Second, List<string> Calls, OnboardingUndoState? AfterSecond, string BrandUndo, bool BrandKeepsFirstUndo, OnboardingResult Further, NameClaimState ContosoState, NameClaimState BrandState, string? OrganizationName);

    private sealed record BetweenBrandsOutcome(OnboardingResult Stopped, string Reclaimed, List<string> BrandRecord, OnboardingResult Undone, List<string> RoastersCalls, bool RoastersKeepsFirstUndo, OnboardingUndoState? State, int Brands);

    private sealed record ReviewerSequenceOutcome(string First, string BrandsBegun, string Apply, OnboardingUndoState AfterApply, OnboardingResult Undone, string Left, OnboardingResult Corrected, string? OrganizationName);

    private sealed record LateClaim(ObjectDataRepository Store, MemoryOrganizations Profiles, MemoryNameClaims Claims, OnboardingResult First, OnboardingResult Second);

    private sealed record LateClaimOutcome(OnboardingResult First, OnboardingResult Second, OnboardingResult Whole, int Writes, List<string> Lines);

    private sealed record UnrecordedTenantOutcome(string Undo, bool NothingHeld, OnboardingUndoState State, int Brands);

    private sealed record ResumeOutcome(int Writes, string Expected, List<string> Lines);

    private sealed record RerunNotesOutcome(int Writes, List<string> Lines);

    private sealed record OwnKeyOutcome(OnboardingResult Stopped, OnboardingResult Undone, string Between, string Plan, string Again, NameClaim? Organization, NameClaim? Brand);

    private sealed record UnfinishedOutcome(OnboardingUndoState State, string SameKeyPlan, string SameKeyApply, string OtherKeyApply, bool NothingWritten, List<string> UnchangedPlanNotes, List<string> HoldingPlanNotes);
}
