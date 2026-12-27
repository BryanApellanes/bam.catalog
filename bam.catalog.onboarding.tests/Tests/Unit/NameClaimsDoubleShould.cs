using Bam.Test;
using Bam.Protocol.Claims;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The name-claims test double keeps the pinned bam.protocol#356 contract's rules, so the steps' tests mean what the
/// real store will. bam.protocol#356 replaces the double and should pass the same cases.
/// </summary>
[UnitTestMenu("Name claims double Should", Selector = "nameclaimsdouble")]
public class NameClaimsDoubleShould : UnitTestMenuContainer
{
    [UnitTest]
    public void HoldOnlyForItsTenantAndOrderWithNoMarkButPublished()
    {
        When.A<NameClaimsDoubleShould>("holds contoso for the wrong tenant, the wrong order, with a member mark, with a published mark, and twice", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            claims.ClaimAsync("fabrikam", NameKind.Organization, "t2", "fabrikam@dev").GetAwaiter().GetResult();
            claims.MarkLiveAsync("fabrikam", "t2", NameMark.Member, "a1").GetAwaiter().GetResult();
            claims.MarkLiveAsync("contoso", "t1", NameMark.Published, null).GetAwaiter().GetResult();
            return new HoldRulesOutcome(
                Describe(claims.HoldAsync("contoso", "t9", "contoso@dev", "u1").GetAwaiter().GetResult()),
                Describe(claims.HoldAsync("contoso", "t1", "contoso@test", "u1").GetAwaiter().GetResult()),
                Describe(claims.HoldAsync("fabrikam", "t2", "fabrikam@dev", "u1").GetAwaiter().GetResult()),
                Describe(claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult()),
                Describe(claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult()),
                Describe(claims.MarkLiveAsync("contoso", "t1", NameMark.Member, "a2").GetAwaiter().GetResult()));
        })
        .TheTest
        .ShouldPass<HoldRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"another tenant can't hold it ({outcome.WrongTenant})", outcome.WrongTenant == "Refused NotOwner");
            because.ItsTrue($"nor another order ({outcome.WrongOrder})", outcome.WrongOrder == "Refused WrongOrder");
            because.ItsTrue($"a member mark refuses the hold ({outcome.MemberMark})", outcome.MemberMark == "Refused HasMarks");
            because.ItsTrue($"a published mark doesn't ({outcome.Published})", outcome.Published == "Applied Held 1");
            because.ItsTrue($"holding again is idempotent ({outcome.Again})", outcome.Again == "Applied Held 1");
            because.ItsTrue($"and a held claim refuses new marks ({outcome.MarkWhileHeld})", outcome.MarkWhileHeld == "Refused Held");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void UnholdOnlyForTheSameTenantAndOrderKeepingMarks()
    {
        When.A<NameClaimsDoubleShould>("unholds contoso as another tenant, another order, then twice as its own", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            claims.MarkLiveAsync("contoso", "t1", NameMark.Published, null).GetAwaiter().GetResult();
            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            return new UnholdRulesOutcome(
                Describe(claims.UnholdAsync("contoso", "t9", "contoso@dev").GetAwaiter().GetResult()),
                Describe(claims.UnholdAsync("contoso", "t1", "other@dev").GetAwaiter().GetResult()),
                Describe(claims.UnholdAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult()),
                Describe(claims.UnholdAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult()),
                claims.Peek("contoso")!.TenantId);
        })
        .TheTest
        .ShouldPass<UnholdRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"another tenant can't ({outcome.WrongTenant})", outcome.WrongTenant == "Refused NotOwner");
            because.ItsTrue($"nor another order ({outcome.WrongOrder})", outcome.WrongOrder == "Refused WrongOrder");
            because.ItsTrue($"its own goes back to claimed with its mark ({outcome.First})", outcome.First == "Applied Claimed 1");
            because.ItsTrue($"again, it's idempotent ({outcome.Second})", outcome.Second == "Applied Claimed 1");
            because.ItsTrue("keeping the tenant", outcome.Tenant == "t1");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReclaimOnlyWhileHeldForTheOrderItCorrects()
    {
        When.A<NameClaimsDoubleShould>("reclaims contoso while claimed, for the wrong order, then for its order once its undo finished, then again", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            string whileClaimed = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult();
            claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult();
            string wrongOrder = Describe(claims.ReclaimAsync("contoso", "other@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            string right = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "northwind@dev").GetAwaiter().GetResult());
            string again = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "northwind@dev").GetAwaiter().GetResult());
            int writes = claims.Writes;
            NameClaim now = claims.Peek("contoso")!;
            return new ReclaimRulesOutcome(whileClaimed, wrongOrder, right, now.TenantId + "/" + now.OrderKey, again, writes);
        })
        .TheTest
        .ShouldPass<ReclaimRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"not while claimed ({outcome.WhileClaimed})", outcome.WhileClaimed == "Refused NotHeld");
            because.ItsTrue($"not for another order ({outcome.WrongOrder})", outcome.WrongOrder == "Refused WrongOrder");
            because.ItsTrue($"for its order, with the new tenant and order ({outcome.Right}, {outcome.Now})", outcome.Right == "Applied Claimed 0" && outcome.Now == "t2/northwind@dev");
            because.ItsTrue($"and the same reclaim again is idempotent, writing nothing ({outcome.Again}, {outcome.Writes} writes)", outcome.Again == "Applied Claimed 0" && outcome.Writes == 5);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReleaseOnlyWithNoMarksAndReclaimARelease()
    {
        When.A<NameClaimsDoubleShould>("releases a published name, a never-live name, and claims the released one again", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            claims.MarkLiveAsync("contoso", "t1", NameMark.Published, null).GetAwaiter().GetResult();
            claims.ClaimAsync("typo", NameKind.Organization, "t2", "typo@dev").GetAwaiter().GetResult();
            string published = Describe(claims.ReleaseAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult());
            string otherTenant = Describe(claims.ReleaseAsync("typo", "t9", "typo@dev").GetAwaiter().GetResult());
            string neverLive = Describe(claims.ReleaseAsync("typo", "t2", "typo@dev").GetAwaiter().GetResult());
            string claimedAgain = Describe(claims.ClaimAsync("typo", NameKind.Brand, "t3", "fabrikam@dev").GetAwaiter().GetResult());
            string taken = Describe(claims.ClaimAsync("contoso", NameKind.Organization, "t4", "x@dev").GetAwaiter().GetResult());
            string capital = Describe(claims.ClaimAsync("Contoso", NameKind.Organization, "t4", "x@dev").GetAwaiter().GetResult());
            claims.Reserve("geminisunshine", "geminisunshine@prod");
            string reserved = Describe(claims.ClaimAsync("geminisunshine", NameKind.Organization, "t5", "someone@prod").GetAwaiter().GetResult());
            string keptFor = Describe(claims.ClaimAsync("geminisunshine", NameKind.Organization, "t5", "geminisunshine@prod").GetAwaiter().GetResult());
            return new ReleaseRulesOutcome(published, otherTenant, neverLive, claimedAgain, taken, capital, reserved, keptFor);
        })
        .TheTest
        .ShouldPass<ReleaseRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a published name is never released ({outcome.Published})", outcome.Published == "Refused HasMarks");
            because.ItsTrue($"another tenant can't release ({outcome.OtherTenant})", outcome.OtherTenant == "Refused NotOwner");
            because.ItsTrue($"a never-live name can be ({outcome.NeverLive})", outcome.NeverLive == "Applied Released 0");
            because.ItsTrue($"and claimed again, as one conditional update ({outcome.ClaimedAgain})", outcome.ClaimedAgain == "Applied Claimed 0");
            because.ItsTrue($"a claimed name can't be claimed ({outcome.Taken})", outcome.Taken == "Refused AlreadyClaimed");
            because.ItsTrue($"capitals are refused, not folded ({outcome.Capital})", outcome.Capital == "Refused InvalidName");
            because.ItsTrue($"a reserved name is kept for its order only ({outcome.Reserved}, {outcome.KeptFor})", outcome.Reserved == "Refused Reserved" && outcome.KeptFor == "Applied Claimed 0");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseEveryChangeWhenUnreachableWithoutThrowing()
    {
        When.A<NameClaimsDoubleShould>("calls every change on an unreachable store", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            claims.Unreachable = true;
            List<string> results = new List<string>
            {
                Describe(claims.ClaimAsync("fabrikam", NameKind.Organization, "t2", "fabrikam@dev").GetAwaiter().GetResult()),
                Describe(claims.MarkLiveAsync("contoso", "t1", NameMark.Published, null).GetAwaiter().GetResult()),
                Describe(claims.RemoveMemberMarkAsync("contoso", "t1", "a1").GetAwaiter().GetResult()),
                Describe(claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult()),
                Describe(claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult()),
                Describe(claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult()),
                Describe(claims.UnholdAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult()),
                Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t3", "contoso@dev").GetAwaiter().GetResult()),
                Describe(claims.ReleaseAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult()),
            };
            return new UnreachableRulesOutcome(results, claims.OwnerAsync("contoso").GetAwaiter().GetResult() is NameOwnerResult.Refused { Reason: NameClaimRefusal.Unreachable }, claims.Writes);
        })
        .TheTest
        .ShouldPass<UnreachableRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every change is refused as unreachable ({string.Join(", ", outcome.Results)})", outcome.Results.Count == 9 && outcome.Results.All(result => result == "Refused Unreachable"));
            because.ItsTrue("the owner lookup says it couldn't answer, never 'no claim'", outcome.OwnerUnreachable);
            because.ItsTrue($"and nothing changed after the first claim ({outcome.Writes})", outcome.Writes == 1);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseUnholdOnceRemovalBeganAndReclaimOrReleaseUntilTheUndoFinished()
    {
        When.A<NameClaimsDoubleShould>("walks contoso's undo through hold, begin removal and finish, trying every other call at each point", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            string beginBeforeHold = Describe(claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult());
            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            string finishBeforeBegin = Describe(claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult());
            string reclaimWhileHolding = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            string releaseWhileHolding = Describe(claims.ReleaseAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult());
            string begin = Describe(claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult());
            string beginAgain = Describe(claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult());
            string beginOtherUndo = Describe(claims.BeginUndoRemovalAsync("contoso", "u2").GetAwaiter().GetResult());
            string unholdAfterBegin = Describe(claims.UnholdAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult());
            string holdAgain = Describe(claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult());
            string reclaimBeforeFinish = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            string releaseBeforeFinish = Describe(claims.ReleaseAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult());
            string finish = Describe(claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult());
            string finishAgain = Describe(claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult());
            string unholdAfterFinish = Describe(claims.UnholdAsync("contoso", "t1", "contoso@dev").GetAwaiter().GetResult());
            string reclaimAfterFinish = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            return new UndoRulesOutcome(beginBeforeHold, finishBeforeBegin, reclaimWhileHolding, releaseWhileHolding, begin, beginAgain, beginOtherUndo, unholdAfterBegin, holdAgain, reclaimBeforeFinish, releaseBeforeFinish, finish, finishAgain, unholdAfterFinish, reclaimAfterFinish);
        })
        .TheTest
        .ShouldPass<UndoRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"removal begins only on a held name ({outcome.BeginBeforeHold})", outcome.BeginBeforeHold == "Refused NotHeld");
            because.ItsTrue($"an undo finishes only after it began removing ({outcome.FinishBeforeBegin})", outcome.FinishBeforeBegin == "Refused UndoRemovalNotStarted");
            because.ItsTrue($"while holding, reclaim and release wait for the undo ({outcome.ReclaimWhileHolding}, {outcome.ReleaseWhileHolding})", outcome.ReclaimWhileHolding == "Refused UndoUnfinished" && outcome.ReleaseWhileHolding == "Refused UndoUnfinished");
            because.ItsTrue($"begin applies, and again is idempotent ({outcome.Begin}, {outcome.BeginAgain})", outcome.Begin == "Applied Held 0" && outcome.BeginAgain == "Applied Held 0");
            because.ItsTrue($"another undo can't begin it ({outcome.BeginOtherUndo})", outcome.BeginOtherUndo == "Refused WrongUndo");
            because.ItsTrue($"unhold after begin removal is refused ({outcome.UnholdAfterBegin})", outcome.UnholdAfterBegin == "Refused UndoRemovalStarted");
            because.ItsTrue($"the same undo holding again is idempotent ({outcome.HoldAgain})", outcome.HoldAgain == "Applied Held 0");
            because.ItsTrue($"release and reclaim before finish are refused ({outcome.ReclaimBeforeFinish}, {outcome.ReleaseBeforeFinish})", outcome.ReclaimBeforeFinish == "Refused UndoUnfinished" && outcome.ReleaseBeforeFinish == "Refused UndoUnfinished");
            because.ItsTrue($"finish applies, and again is idempotent ({outcome.Finish}, {outcome.FinishAgain})", outcome.Finish == "Applied Held 0" && outcome.FinishAgain == "Applied Held 0");
            because.ItsTrue($"a finished undo still never unholds ({outcome.UnholdAfterFinish})", outcome.UnholdAfterFinish == "Refused UndoRemovalStarted");
            because.ItsTrue($"and the corrected order can now reclaim it ({outcome.ReclaimAfterFinish})", outcome.ReclaimAfterFinish == "Applied Claimed 0");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AnswerWhoOwnsANameWithoutEverSayingNull()
    {
        When.A<NameClaimsDoubleShould>("asks who owns a claimed name, an unclaimed one and a retired one, and claims the same name twice", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            claims.Put(new NameClaim("oldname", NameKind.Organization, "t0", "oldname@dev", NameClaimState.Retired, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            string again = Describe(claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult());
            string badTenant = Describe(claims.ClaimAsync("fabrikam", NameKind.Organization, " ", "fabrikam@dev").GetAwaiter().GetResult());
            return new OwnerRulesOutcome(
                Owner(claims.OwnerAsync("contoso").GetAwaiter().GetResult()) + " " + again,
                Owner(claims.OwnerAsync("northwind").GetAwaiter().GetResult()) + " " + badTenant,
                Owner(claims.OwnerAsync("oldname").GetAwaiter().GetResult()));
        })
        .TheTest
        .ShouldPass<OwnerRulesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a claimed name is found, and claiming it again for the same tenant and order is idempotent ({outcome.Claimed})", outcome.Claimed == "Found Claimed Applied Claimed 0");
            because.ItsTrue($"an unclaimed name says no claim, and a blank tenant id is refused ({outcome.Unclaimed})", outcome.Unclaimed == "NoClaim Refused InvalidTenantId");
            because.ItsTrue($"a retired name is found as retired ({outcome.Retired})", outcome.Retired == "Found Retired");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string Owner(NameOwnerResult result) => result switch
    {
        NameOwnerResult.Found found => $"Found {found.Claim.State}",
        NameOwnerResult.NoClaim => "NoClaim",
        NameOwnerResult.Refused refused => $"Refused {refused.Reason}",
        _ => "unknown",
    };

    [UnitTest]
    public void CarryTheUndoOnTheClaimAndRefuseAnotherUndo()
    {
        When.A<NameClaimsDoubleShould>("holds, begins and finishes one undo, tries each step with another undo id, then reclaims (bam.protocol#361 round 1)", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            string claimed = Stage(claims.Peek("contoso"));
            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            string holding = Stage(claims.Peek("contoso"));
            string holdOther = Describe(claims.HoldAsync("contoso", "t1", "contoso@dev", "u2").GetAwaiter().GetResult());
            claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult();
            string removing = Stage(claims.Peek("contoso"));
            string finishOther = Describe(claims.FinishUndoAsync("contoso", "u2").GetAwaiter().GetResult());
            claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult();
            string finished = Stage(claims.Peek("contoso"));
            claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult();
            string reclaimed = Stage(claims.Peek("contoso"));
            return new UndoRecordOutcome(claimed, holding, holdOther, removing, finishOther, finished, reclaimed);
        })
        .TheTest
        .ShouldPass<UndoRecordOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a fresh claim has no undo ({outcome.Claimed})", outcome.Claimed == "Claimed none");
            because.ItsTrue($"holding records the undo id and stage ({outcome.Holding})", outcome.Holding == "Held u1 Holding");
            because.ItsTrue($"another undo can't hold it ({outcome.HoldOther})", outcome.HoldOther == "Refused WrongUndo");
            because.ItsTrue($"beginning removal moves the stage on ({outcome.Removing})", outcome.Removing == "Held u1 Removing");
            because.ItsTrue($"another undo can't finish it ({outcome.FinishOther})", outcome.FinishOther == "Refused WrongUndo");
            because.ItsTrue($"a finished undo leaves the name held ({outcome.Finished})", outcome.Finished == "Held u1 Finished");
            because.ItsTrue($"and reclaiming clears the undo ({outcome.Reclaimed})", outcome.Reclaimed == "Claimed none");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FollowTheRoundTwoRules()
    {
        When.A<NameClaimsDoubleShould>("releases a retired row, reuses tenant ids, and repeats a hold after begin and finish (bam.protocol#361 round 2)", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.Put(new NameClaim("oldname", NameKind.Organization, "t0", "oldname@dev", NameClaimState.Retired, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
            string releaseRetired = Describe(claims.ReleaseAsync("oldname", "t0", "oldname@dev").GetAwaiter().GetResult());
            string holdRetired = Describe(claims.HoldAsync("oldname", "t0", "oldname@dev", "u0").GetAwaiter().GetResult());

            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            string brandSharesTenant = Describe(claims.ClaimAsync("contoso-coffee", NameKind.Brand, "t1", "contoso@dev").GetAwaiter().GetResult());
            string otherOrganizationSameTenant = Describe(claims.ClaimAsync("fabrikam", NameKind.Organization, "t1", "fabrikam@dev").GetAwaiter().GetResult());

            claims.ClaimAsync("northwind", NameKind.Organization, "t2", "northwind@dev").GetAwaiter().GetResult();
            claims.ReleaseAsync("northwind", "t2", "northwind@dev").GetAwaiter().GetResult();
            string claimAfterRelease = Describe(claims.ClaimAsync("northwind", NameKind.Organization, "t2", "northwind@dev").GetAwaiter().GetResult());
            string claimAfterReleaseNewTenant = Describe(claims.ClaimAsync("northwind", NameKind.Organization, "t3", "northwind@dev").GetAwaiter().GetResult());

            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            DateTime heldUtc = claims.Peek("contoso")!.Undo!.HeldUtc;
            Thread.Sleep(20);
            claims.HoldAsync("contoso", "t1", "contoso@dev", "u1").GetAwaiter().GetResult();
            claims.BeginUndoRemovalAsync("contoso", "u1").GetAwaiter().GetResult();
            claims.FinishUndoAsync("contoso", "u1").GetAwaiter().GetResult();
            NameClaim finished = claims.Peek("contoso")!;
            string reclaimToSpentTenant = Describe(claims.ReclaimAsync("contoso", "contoso@dev", "t2", "contoso@dev").GetAwaiter().GetResult());
            return new RoundTwoOutcome(releaseRetired, holdRetired, brandSharesTenant, otherOrganizationSameTenant, claimAfterRelease, claimAfterReleaseNewTenant, finished.Undo!.HeldUtc == heldUtc, finished.UpdatedUtc > heldUtc, reclaimToSpentTenant);
        })
        .TheTest
        .ShouldPass<RoundTwoOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every write on a retired row says Retired ({outcome.ReleaseRetired}, {outcome.HoldRetired})", outcome.ReleaseRetired == "Refused Retired" && outcome.HoldRetired == "Refused Retired");
            because.ItsTrue($"an organization's brand shares its tenant id ({outcome.BrandSharesTenant})", outcome.BrandSharesTenant == "Applied Claimed 0");
            because.ItsTrue($"another organization can't use it ({outcome.OtherOrganizationSameTenant})", outcome.OtherOrganizationSameTenant == "Refused InvalidTenantId");
            because.ItsTrue($"a claim after a release isn't a repeat, so the old id is refused ({outcome.ClaimAfterRelease})", outcome.ClaimAfterRelease == "Refused InvalidTenantId");
            because.ItsTrue($"but a new id claims it ({outcome.ClaimAfterReleaseNewTenant})", outcome.ClaimAfterReleaseNewTenant == "Applied Claimed 0");
            because.ItsTrue("the hold time survives a repeated hold, begin and finish, though the row changed", outcome.HeldUtcKept && outcome.RowChangedAfterHold);
            because.ItsTrue($"and a reclaim can't take a spent id ({outcome.ReclaimToSpentTenant})", outcome.ReclaimToSpentTenant == "Refused InvalidTenantId");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FollowTheRoundTwoFinalRules()
    {
        When.A<NameClaimsDoubleShould>("repeats a claim as another kind, looks up a name with capitals, and marks a refused acceptance (bam.protocol#361 round 2, de2207a5)", () => this, _ =>
        {
            MemoryNameClaims claims = new MemoryNameClaims();
            claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult();
            string sameKind = Describe(claims.ClaimAsync("contoso", NameKind.Organization, "t1", "contoso@dev").GetAwaiter().GetResult());
            string otherKind = Describe(claims.ClaimAsync("contoso", NameKind.Brand, "t1", "contoso@dev").GetAwaiter().GetResult());
            string capitals = claims.OwnerAsync("Contoso").GetAwaiter().GetResult() switch
            {
                NameOwnerResult.Refused refused => $"Refused {refused.Reason}",
                NameOwnerResult.Found => "Found",
                _ => "NoClaim",
            };
            claims.RefuseAcceptance("a-refused");
            string refusedMember = Describe(claims.MarkLiveAsync("contoso", "t1", NameMark.Member, "a-refused").GetAwaiter().GetResult());
            string otherMember = Describe(claims.MarkLiveAsync("contoso", "t1", NameMark.Member, "a-ok").GetAwaiter().GetResult());
            return new RoundTwoFinalOutcome(sameKind, otherKind, capitals, refusedMember, otherMember);
        })
        .TheTest
        .ShouldPass<RoundTwoFinalOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the same kind repeats ({outcome.SameKind})", outcome.SameKind == "Applied Claimed 0");
            because.ItsTrue($"another kind is AlreadyClaimed ({outcome.OtherKind})", outcome.OtherKind == "Refused AlreadyClaimed");
            because.ItsTrue($"a name with capitals is InvalidName ({outcome.Capitals})", outcome.Capitals == "Refused InvalidName");
            because.ItsTrue($"a member mark for a refused acceptance is MarkNotAllowed ({outcome.RefusedMember})", outcome.RefusedMember == "Refused MarkNotAllowed");
            because.ItsTrue($"another acceptance still marks ({outcome.OtherMember})", outcome.OtherMember == "Applied Claimed 1");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string Stage(NameClaim? claim) => claim is null ? "missing" : claim.Undo is null ? $"{claim.State} none" : $"{claim.State} {claim.Undo.UndoId} {claim.Undo.Stage}";

    private static string Describe(NameClaimResult result) => result switch
    {
        NameClaimResult.Applied applied when applied.IsApplied => $"Applied {applied.Claim.State} {applied.Claim.Marks.Count}",
        NameClaimResult.Refused refused when !refused.IsApplied => $"Refused {refused.Reason}",
        _ => "unknown",
    };

    private sealed record RoundTwoFinalOutcome(string SameKind, string OtherKind, string Capitals, string RefusedMember, string OtherMember);

    private sealed record RoundTwoOutcome(string ReleaseRetired, string HoldRetired, string BrandSharesTenant, string OtherOrganizationSameTenant, string ClaimAfterRelease, string ClaimAfterReleaseNewTenant, bool HeldUtcKept, bool RowChangedAfterHold, string ReclaimToSpentTenant);

    private sealed record UndoRecordOutcome(string Claimed, string Holding, string HoldOther, string Removing, string FinishOther, string Finished, string Reclaimed);

    private sealed record HoldRulesOutcome(string WrongTenant, string WrongOrder, string MemberMark, string Published, string Again, string MarkWhileHeld);

    private sealed record UnholdRulesOutcome(string WrongTenant, string WrongOrder, string First, string Second, string Tenant);

    private sealed record ReclaimRulesOutcome(string WhileClaimed, string WrongOrder, string Right, string Now, string Again, int Writes);

    private sealed record ReleaseRulesOutcome(string Published, string OtherTenant, string NeverLive, string ClaimedAgain, string Taken, string Capital, string Reserved, string KeptFor);

    private sealed record UnreachableRulesOutcome(List<string> Results, bool OwnerUnreachable, int Writes);

    private sealed record UndoRulesOutcome(string BeginBeforeHold, string FinishBeforeBegin, string ReclaimWhileHolding, string ReleaseWhileHolding, string Begin, string BeginAgain, string BeginOtherUndo, string UnholdAfterBegin, string HoldAgain, string ReclaimBeforeFinish, string ReleaseBeforeFinish, string Finish, string FinishAgain, string UnholdAfterFinish, string ReclaimAfterFinish);

    private sealed record OwnerRulesOutcome(string Claimed, string Unclaimed, string Retired);
}
