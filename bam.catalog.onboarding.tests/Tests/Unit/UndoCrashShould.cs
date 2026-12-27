using Bam.Data.Objects;
using Bam.Protocol.Data;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// Undo resumes from the ledger after the run dies between any two of its steps (bam.protocol#361's undo order: check,
/// hold with the undo id, check again, begin removal then record "removal started", remove, finish). Uses the
/// name-claims double, whose <see cref="MemoryNameClaims.CrashAfter"/> applies a call and then throws, as a run that
/// died before it heard the answer. bam.protocol#356 replaces the double.
/// </summary>
[UnitTestMenu("Undo crash Should", Selector = "undocrash")]
public class UndoCrashShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder ContosoWithBrand = OnboardingStores.Contoso with { Brands = new[] { new OnboardingBrand { Handle = "seattlesbest", Name = "Seattle's Best", Applications = new[] { "identity" } } } };

    private const string Finished = "undone: finished, ledger Undone, contoso held+finished, seattlesbest held+finished, 0 hosts, organization gone";

    [UnitTest]
    public void ResumeAnUndoThatDiedBetweenAnyTwoSteps()
    {
        When.A<UndoCrashShould>("crashes contoso's undo after each claim-store call in turn, then runs undo again", () => this, _ =>
        {
            List<string> lines = new List<string>();
            foreach (string call in new[] { "Hold seattlesbest", "Hold contoso", "BeginUndoRemoval seattlesbest", "BeginUndoRemoval contoso", "FinishUndo seattlesbest", "FinishUndo contoso" })
            {
                ObjectDataRepository store = OnboardingStores.Create(nameof(ResumeAnUndoThatDiedBetweenAnyTwoSteps) + "-" + call.Replace(' ', '-'));
                ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
                MemoryNameClaims claims = new MemoryNameClaims();
                OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
                run.Apply(ContosoWithBrand, "owner");
                claims.CrashAfter(call);
                string crashed = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
                string undoIdBefore = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoId ?? "none";
                OnboardingResult again = run.Undo(ContosoWithBrand.Key, "owner");
                bool sameUndo = claims.UndoOf("contoso")!.UndoId == undoIdBefore;
                lines.Add($"{call}: {(crashed.StartsWith("InvalidOperationException: The run died after", StringComparison.Ordinal) ? "died" : crashed)}, same undo id {sameUndo}, {Describe(again, store, profiles, claims)}");
            }
            return new CrashLines(lines);
        })
        .TheTest
        .ShouldPass<CrashLines>((because, outcome) =>
        {
            foreach (string line in outcome.Lines)
            {
                because.ItsTrue($"the rerun finishes the undo with the same undo id ({line})", line.EndsWith(": died, same undo id True, " + Finished, StringComparison.Ordinal));
            }
            because.ItsTrue("every crash point was tried", outcome.Lines.Count == 6);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void CarryOnWhenRemovalBeganBeforeTheLedgerHeard()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(CarryOnWhenRemovalBeganBeforeTheLedgerHeard));

        When.A<UndoCrashShould>("crashes contoso's undo after the claim store began removal for seattlesbest, then reruns undo while billing now says live", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            FixedLiveCheck billing = new FixedLiveCheck("billing", LiveAnswer.No, LiveAnswer.No, LiveAnswer.Yes);
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, billing);
            run.Apply(ContosoWithBrand, "owner");
            claims.CrashAfter("BeginUndoRemoval seattlesbest");
            OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            OnboardingUndoState afterCrash = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoState;
            claims.Calls.Clear();
            OnboardingResult again = run.Undo(ContosoWithBrand.Key, "owner");
            return new RemovalBeganOutcome(afterCrash, Describe(again, store, profiles, claims), claims.Calls.Where(entry => !entry.StartsWith("Owner", StringComparison.Ordinal)).ToList());
        })
        .TheTest
        .ShouldPass<RemovalBeganOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the ledger never heard that removal started ({outcome.AfterCrash})", outcome.AfterCrash == OnboardingUndoState.Holding);
            because.ItsTrue($"the rerun's refusal tried to give names back, the claim store said removal began, and it carried on ({string.Join(", ", outcome.Calls)})",
                outcome.Calls.SequenceEqual(new[] { "Unhold seattlesbest", "BeginUndoRemoval seattlesbest", "BeginUndoRemoval contoso", "FinishUndo contoso", "FinishUndo seattlesbest" }));
            because.ItsTrue($"so the undo finished ({outcome.Result})", outcome.Result == Finished);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LetApplyGiveNamesBackOnlyBeforeRemovalBegan()
    {
        When.A<UndoCrashShould>("crashes contoso's undo after its holds, and another after it began removal, then applies each again", () => this, _ =>
        {
            List<string> lines = new List<string>();
            foreach (string call in new[] { "Hold contoso", "BeginUndoRemoval contoso" })
            {
                ObjectDataRepository store = OnboardingStores.Create(nameof(LetApplyGiveNamesBackOnlyBeforeRemovalBegan) + "-" + call.Replace(' ', '-'));
                ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
                MemoryNameClaims claims = new MemoryNameClaims();
                OnboardingRun run = OnboardingStores.Run(profiles, store, claims);
                run.Apply(ContosoWithBrand, "owner");
                claims.CrashAfter(call);
                OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
                string applied = OnboardingStores.Catch(() => run.Apply(ContosoWithBrand, "owner"));
                OnboardingOrderRecord order = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!;
                lines.Add($"{applied} | ledger {order.UndoState} {(order.UndoId is null ? "no undo" : "undo kept")} | contoso {claims.Peek("contoso")!.State} | seattlesbest {claims.Peek("seattlesbest")!.State}");
            }
            return new CrashLines(lines);
        })
        .TheTest
        .ShouldPass<CrashLines>((because, outcome) =>
        {
            because.ItsTrue($"before removal began, apply gives the names back and clears the undo ({outcome.Lines[0]})", outcome.Lines[0] == "no exception | ledger None no undo | contoso Claimed | seattlesbest Claimed");
            because.ItsTrue($"after it began, apply refuses and records that removal started ({outcome.Lines[1]})",
                outcome.Lines[1] == "OnboardingRefusedException: An undo of contoso@dev is unfinished. Run undo again to finish it. | ledger Removing undo kept | contoso Held | seattlesbest Held");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void StopWithTheOutcomeUnknownWhenTheClaimStoreDoesntAnswer()
    {
        ObjectDataRepository store = OnboardingStores.Create(nameof(StopWithTheOutcomeUnknownWhenTheClaimStoreDoesntAnswer));

        When.A<UndoCrashShould>("undoes contoso while the claim store answers the first check, then stops answering, then answers again", () => this, _ =>
        {
            ProfileManager profiles = new ProfileManager(new EncryptedProfileRepository(store));
            MemoryNameClaims claims = new MemoryNameClaims();
            UnreachableAfterCheck goesQuiet = new UnreachableAfterCheck(claims);
            OnboardingRun run = OnboardingStores.Run(profiles, store, claims, goesQuiet);
            run.Apply(ContosoWithBrand, "owner");
            claims.Calls.Clear();
            string stopped = OnboardingStores.Catch(() => run.Undo(ContosoWithBrand.Key, "owner"));
            int holdTries = claims.Calls.Count(entry => entry == "Hold seattlesbest");
            OnboardingUndoState state = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!.UndoState;
            int hosts = store.RetrieveAll<HostData>().Count();
            claims.Unreachable = false;
            goesQuiet.Quiet = false;
            OnboardingResult again = run.Undo(ContosoWithBrand.Key, "owner");
            return new UnknownOutcome(stopped, holdTries, state, hosts, Describe(again, store, profiles, claims));
        })
        .TheTest
        .ShouldPass<UnknownOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the run stops and says the outcome is unknown ({outcome.Stopped})",
                outcome.Stopped == "OnboardingRefusedException: The undo of contoso@dev stopped: brands: the name claims didn't answer for seattlesbest, so whether it was held is unknown. Nothing was removed; run undo again to carry on, or apply to give the names back.");
            because.ItsTrue($"after repeating the same call ({outcome.HoldTries} tries)", outcome.HoldTries == NameClaimSteps.Attempts);
            because.ItsTrue($"the ledger keeps the undo where it stopped, nothing removed ({outcome.State}, {outcome.Hosts} hosts)", outcome.State == OnboardingUndoState.Holding && outcome.Hosts == 2);
            because.ItsTrue($"and the rerun finishes it ({outcome.Again})", outcome.Again == Finished);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string Describe(OnboardingResult result, ObjectDataRepository store, ProfileManager profiles, MemoryNameClaims claims)
    {
        OnboardingOrderRecord order = new RepositoryOnboardingLedger(store).FindOrder(ContosoWithBrand.Key)!;
        return $"undone: {(result.Finished ? "finished" : "stopped at " + result.FailedStep + ": " + result.Failure)}, ledger {order.UndoState}, contoso {Claim(claims, "contoso")}, seattlesbest {Claim(claims, "seattlesbest")}, {store.RetrieveAll<HostData>().Count()} hosts, organization {(profiles.FindOrganizationByHandle("contoso") is null ? "gone" : "kept")}";
    }

    private static string Claim(MemoryNameClaims claims, string name)
    {
        NameUndo? undo = claims.UndoOf(name);
        return claims.Peek(name)!.State.ToString().ToLowerInvariant() + (undo is not null && undo.Finished ? "+finished" : string.Empty);
    }

    // A live source that answers "not live" and then makes the claim store go quiet, so the holds after the first check get no answer.
    private sealed class UnreachableAfterCheck : ILiveCheck
    {
        private readonly MemoryNameClaims _claims;

        public UnreachableAfterCheck(MemoryNameClaims claims) => _claims = claims;

        public bool Quiet { get; set; } = true;

        public string Source => "invitations";

        public LiveAnswer Check(LiveCheckSubject subject)
        {
            _claims.Unreachable = Quiet;
            return LiveAnswer.No;
        }
    }

    private sealed record CrashLines(List<string> Lines);

    private sealed record RemovalBeganOutcome(OnboardingUndoState AfterCrash, string Result, List<string> Calls);

    private sealed record UnknownOutcome(string Stopped, int HoldTries, OnboardingUndoState State, int Hosts, string Again);
}
