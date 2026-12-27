using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// The run's order rules from the onboarding design's revision 13 (threeheadz-tracker#94): listing is required, the
/// ledger keeps the actor, the content hash and the normalised order, a changed order is refused except after an undo,
/// undo takes only the order key and asks every step and every live source first.
/// </summary>
[UnitTestMenu("Onboarding order rules Should", Selector = "onboardrules")]
public class OnboardingOrderRulesShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = OnboardingStores.Contoso;

    [UnitTest]
    public void RefuseAnOrderWithoutListing()
    {
        When.A<OnboardingOrderRulesShould>("plans and applies an order that doesn't say listed or unlisted (bamtk#518)", () => this, _ =>
        {
            List<string> calls = new List<string>();
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(new[] { new RecordingStep("one", calls) }, ledger);
            string plan = OnboardingStores.Catch(() => run.Plan(Contoso with { Listing = null }));
            string apply = OnboardingStores.Catch(() => run.Apply(Contoso with { Listing = null }, "owner-account"));
            return new NoListingOutcome(plan, apply, ledger.Writes, calls);
        })
        .TheTest
        .ShouldPass<NoListingOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the plan is refused ({outcome.Plan})", outcome.Plan.StartsWith("OnboardingRefusedException: The order must say listed or unlisted", StringComparison.Ordinal));
            because.ItsTrue($"so is the apply ({outcome.Apply})", outcome.Apply.StartsWith("OnboardingRefusedException: The order must say listed or unlisted", StringComparison.Ordinal));
            because.ItsTrue("before any step was asked or anything written", outcome.Calls.Count == 0 && outcome.Writes == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseAChangedOrderWithTheDesignsWords()
    {
        When.A<OnboardingOrderRulesShould>("applies contoso as alice, then plans, applies and resumes a changed contoso", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = new List<RecordingStep> { new RecordingStep("one", calls), new RecordingStep("two", calls) };
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(steps, ledger);
            run.Apply(Contoso, "alice-account");
            int writes = ledger.Writes;
            string changedApply = OnboardingStores.Catch(() => run.Apply(Contoso with { Name = "Contoso Ltd" }, "alice-account"));
            string changedPlan = OnboardingStores.Catch(() => run.Plan(Contoso with { Applications = new[] { "identity", "logger" } }));
            string sameAgain = OnboardingStores.Catch(() => run.Apply(Contoso, "alice-account"));
            int writesAfter = ledger.Writes - writes;

            // A run that stopped part-way, resumed with other contents.
            List<RecordingStep> stopping = new List<RecordingStep> { new RecordingStep("one", calls), new RecordingStep("two", calls) { FailTimes = 1 } };
            MemoryOnboardingLedger stoppedLedger = new MemoryOnboardingLedger();
            OnboardingRun stopped = new OnboardingRun(stopping, stoppedLedger);
            stopped.Apply(Contoso, "alice-account");
            string changedResume = OnboardingStores.Catch(() => stopped.Apply(Contoso with { Brand = "Contoso Coffee" }, "alice-account"));

            List<string> recorded = ledger.Find(Contoso.Key).Select(record => record.Actor + ":" + (record.ContentHash == Contoso.ContentHash)).ToList();
            OnboardingOrderRecord? order = ledger.FindOrder(Contoso.Key);
            return new ChangedOutcome(changedApply, changedPlan, changedResume, sameAgain, writesAfter, recorded, order);
        })
        .TheTest
        .ShouldPass<ChangedOutcome>((because, outcome) =>
        {
            const string Refusal = "OnboardingRefusedException: This order changed since it was applied. Use the change commands for an existing customer.";
            because.ItsTrue($"a changed apply is refused in exactly the design's words ({outcome.ChangedApply})", outcome.ChangedApply == Refusal);
            because.ItsTrue($"so is a changed plan ({outcome.ChangedPlan})", outcome.ChangedPlan == Refusal);
            because.ItsTrue($"and resuming a stopped run with other contents ({outcome.ChangedResume})", outcome.ChangedResume == Refusal);
            because.ItsTrue($"the same order again is fine ({outcome.SameAgain})", outcome.SameAgain == "no exception");
            because.ItsTrue($"and nothing was written by the refusals or the repeat ({outcome.WritesAfter})", outcome.WritesAfter == 0);
            because.ItsTrue($"every step record names alice's account and the order's contents ({string.Join(",", outcome.Recorded)})", outcome.Recorded.Count == 2 && outcome.Recorded.All(actor => actor == "alice-account:True"));
            because.ItsTrue("the ledger keeps the order: its key, hash, normalised contents and actor",
                outcome.Order is not null && outcome.Order.ContentHash == Contoso.ContentHash && outcome.Order.NormalisedOrder == Contoso.Normalised && outcome.Order.Actor == "alice-account" && outcome.Order.UndoState == OnboardingUndoState.None);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AcceptAChangedOrderAfterAnUndo()
    {
        When.A<OnboardingOrderRulesShould>("applies contoso, undoes it by key, then applies a corrected contoso", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = new List<RecordingStep> { new RecordingStep("one", calls), new RecordingStep("two", calls) };
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(steps, ledger);
            run.Apply(Contoso, "owner-account");
            run.Undo(Contoso.Key, "owner-account");
            OnboardingOrder corrected = Contoso with { Name = "Contoso Ltd" };
            List<bool> planned = run.Plan(corrected).Steps.Select(step => step.AlreadyApplied).ToList();
            OnboardingResult applied = run.Apply(corrected, "owner-account");
            string changedAgain = OnboardingStores.Catch(() => run.Apply(Contoso, "owner-account"));
            return new CorrectedOutcome(planned, applied, ledger.FindOrder(Contoso.Key), changedAgain, steps.Select(step => step.LastResuming).ToList());
        })
        .TheTest
        .ShouldPass<CorrectedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the corrected order's plan applies every step afresh", outcome.Planned.All(applied => !applied));
            because.ItsTrue($"the corrected order applies ({string.Join(",", outcome.Applied.Done)})", outcome.Applied.Finished && outcome.Applied.Done.SequenceEqual(new[] { "one", "two" }));
            because.ItsTrue("not as a resume", outcome.Resuming.All(resuming => resuming == false));
            because.ItsTrue("the ledger now keeps the corrected contents", outcome.Stored is not null && outcome.Stored.ContentHash == (Contoso with { Name = "Contoso Ltd" }).ContentHash && outcome.Stored.UndoState == OnboardingUndoState.None);
            because.ItsTrue($"and the refusal applies again once it's live ({outcome.ChangedAgain})", outcome.ChangedAgain.EndsWith(OnboardingRun.ChangedOrderRefusal, StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void UndoFromTheOrderKeyAlone()
    {
        When.A<OnboardingOrderRulesShould>("applies an order with brands and domains, then undoes it by key", () => this, _ =>
        {
            List<string> calls = new List<string>();
            OrderCapturingStep step = new OrderCapturingStep();
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(new IOnboardingStep[] { step }, ledger);
            OnboardingOrder order = Contoso with
            {
                Brands = new[] { new OnboardingBrand { Handle = "seattlesbest", Name = "Seattle's Best", Applications = new[] { "identity" } } },
                CustomerDomains = new[] { new OnboardingCustomerDomain("id.contoso.com", "identity") },
                AdministratorEmail = "admin@contoso.example",
                Corrects = "contoso@dev",
            };
            run.Apply(order, "owner-account");
            string unknown = OnboardingStores.Catch(() => run.Undo("nobody@dev", "owner-account"));
            OnboardingResult undone = run.Undo(order.Key, "owner-account");
            OnboardingOrder? seen = step.Undone;
            return new KeyOutcome(undone, seen, order with { AdministratorEmail = null, Corrects = null, AppliedBy = null }, unknown, ledger.FindOrder(order.Key)?.UndoState);
        })
        .TheTest
        .ShouldPass<KeyOutcome>((because, outcome) =>
        {
            because.ItsTrue("the undo ran from the key", outcome.Undone.Finished && outcome.Undone.Done.SequenceEqual(new[] { "capture" }));
            because.ItsTrue("the step got the order rebuilt from the ledger, contents intact", outcome.Seen is not null && outcome.Seen.Normalised == outcome.Expected.Normalised
                && outcome.Seen.Brands.Single().Name == "Seattle's Best" && outcome.Seen.CustomerDomains.Single().Host == "id.contoso.com" && outcome.Seen.ListingReference == "email 2026-12-20");
            because.ItsTrue("without the administrator's address or the correction, which aren't contents", outcome.Seen is not null && outcome.Seen.AdministratorEmail is null && outcome.Seen.Corrects is null);
            because.ItsTrue($"an unknown key is refused ({outcome.Unknown})", outcome.Unknown == "OnboardingRefusedException: Nothing has been applied for nobody@dev.");
            because.ItsTrue($"and the ledger records the undo as finished ({outcome.State})", outcome.State == OnboardingUndoState.Undone);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheAdministratorsAddressOutOfTheContents()
    {
        When.A<OnboardingOrderRulesShould>("hashes contoso with two administrators' addresses, with brands in another order, and with another name", () => this, _ =>
        {
            OnboardingOrder a = Contoso with { AdministratorEmail = "one@contoso.example", Brands = new[] { new OnboardingBrand { Handle = "b", Name = "B" }, new OnboardingBrand { Handle = "a", Name = "A" } } };
            OnboardingOrder b = Contoso with { AdministratorEmail = "two@contoso.example", Brands = new[] { new OnboardingBrand { Handle = "a", Name = "A" }, new OnboardingBrand { Handle = "b", Name = "B" } } };
            return new HashOutcome(a.ContentHash == b.ContentHash, a.Normalised.Contains("contoso.example", StringComparison.Ordinal), a.ContentHash != (a with { Name = "Other" }).ContentHash, a.ContentHash != (a with { Listing = OnboardingListing.Unlisted }).ContentHash, a.ContentHash.Length);
        })
        .TheTest
        .ShouldPass<HashOutcome>((because, outcome) =>
        {
            because.ItsTrue("the address and the brands' order don't change the hash", outcome.SameHash);
            because.ItsTrue("the address isn't in the normalised order", !outcome.AddressStored);
            because.ItsTrue("but the name and the listing do", outcome.NameChanges && outcome.ListingChanges);
            because.ItsTrue($"it's a SHA-256 in hex ({outcome.Length})", outcome.Length == 64);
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
            string refused = OnboardingStores.Catch(() => run.Undo(Contoso.Key, "owner"));
            List<string> refusedCalls = calls.ToList();
            steps[0].RefuseUndo = null;
            OnboardingResult undone = run.Undo(Contoso.Key, "owner");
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
    public void RefuseUndoWhenALiveSourceSaysYesOrCantTell()
    {
        When.A<OnboardingOrderRulesShould>("undoes contoso against sources answering yes, can't tell, throwing, and listed with no check", () => this, _ =>
        {
            Dictionary<string, string> refusals = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, int> undos = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach ((string name, ILiveCheck[] checks, OnboardingLiveSources sources) in new (string, ILiveCheck[], OnboardingLiveSources)[]
            {
                ("yes", new ILiveCheck[] { new FixedLiveCheck("membership", LiveAnswer.Yes) }, OnboardingLiveSources.None),
                ("cant-tell", new ILiveCheck[] { new FixedLiveCheck("membership", LiveAnswer.CantTell) }, OnboardingLiveSources.None),
                ("throws", new ILiveCheck[] { new FixedLiveCheck("membership", new LiveAnswer?[] { null }) }, OnboardingLiveSources.None),
                ("missing", Array.Empty<ILiveCheck>(), new OnboardingLiveSources(new[] { "membership" }, Array.Empty<string>())),
            })
            {
                List<string> calls = new List<string>();
                List<RecordingStep> steps = new List<RecordingStep> { new RecordingStep("one", calls) };
                OnboardingRun run = new OnboardingRun(steps, new MemoryOnboardingLedger(), checks, sources);
                run.Apply(Contoso, "owner");
                refusals[name] = OnboardingStores.Catch(() => run.Undo(Contoso.Key, "owner"));
                undos[name] = calls.Count(call => call.StartsWith("undo ", StringComparison.Ordinal));
            }
            return new LiveOutcome(refusals, undos);
        })
        .TheTest
        .ShouldPass<LiveOutcome>((because, outcome) =>
        {
            because.ItsTrue($"yes refuses ({outcome.Refusals["yes"]})", outcome.Refusals["yes"] == "OnboardingRefusedException: Nothing was undone. membership says the customer is live. Sources asked: membership: live.");
            because.ItsTrue($"can't tell refuses ({outcome.Refusals["cant-tell"]})", outcome.Refusals["cant-tell"] == "OnboardingRefusedException: Nothing was undone. membership can't tell whether the customer is live. Sources asked: membership: can't tell.");
            because.ItsTrue($"a source that throws didn't answer, and refuses ({outcome.Refusals["throws"]})", outcome.Refusals["throws"] == "OnboardingRefusedException: Nothing was undone. membership didn't answer, so the customer may be live. Sources asked: membership: didn't answer.");
            because.ItsTrue($"so does a source the level lists with no check registered ({outcome.Refusals["missing"]})", outcome.Refusals["missing"] == "OnboardingRefusedException: Nothing was undone. membership didn't answer, so the customer may be live. Sources asked: membership: didn't answer.");
            because.ItsTrue("and no step was undone in any of them", outcome.Undos.Values.All(count => count == 0));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameEverySourceItAskedAndTellNotConnectedFromDidntAnswer()
    {
        When.A<OnboardingOrderRulesShould>("undoes contoso with membership answering no and billing not connected at dev", () => this, _ =>
        {
            List<string> calls = new List<string>();
            FixedLiveCheck membership = new FixedLiveCheck("membership", LiveAnswer.No);
            FixedLiveCheck billing = new FixedLiveCheck("billing", LiveAnswer.Yes);
            OnboardingRun run = new OnboardingRun(new[] { new RecordingStep("one", calls) }, new MemoryOnboardingLedger(), new ILiveCheck[] { membership, billing }, new OnboardingLiveSources(new[] { "membership" }, new[] { "billing" }));
            run.Apply(Contoso, "owner");
            OnboardingResult undone = run.Undo(Contoso.Key, "owner");
            return new SourcesOutcome(undone, billing.Calls, membership.Calls, membership.LastSubject);
        })
        .TheTest
        .ShouldPass<SourcesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the undo ran ({string.Join(",", outcome.Undone.Done)})", outcome.Undone.Finished && outcome.Undone.Done.SequenceEqual(new[] { "one" }));
            because.ItsTrue($"it names every source and its answer ({string.Join(" | ", outcome.Undone.Notes)})", outcome.Undone.Notes.SequenceEqual(new[] { "membership: not live", "billing: not connected at this level" }));
            because.ItsTrue("a source not at this level isn't asked, so it can't refuse", outcome.BillingCalls == 0);
            because.ItsTrue($"a source at this level is asked about this order, before and after the holds ({outcome.MembershipCalls}, {outcome.Subject})", outcome.MembershipCalls == 2 && outcome.Subject?.OrderKey == "contoso@dev" && outcome.Subject.OrganizationHandle == "contoso");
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
            because.ItsTrue("and on a product-host application", findings.Contains("domain parked.test: It takes customer hosts, but logger's customerAddresses is product-host, not named-host."));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    /// <summary>A step that keeps the order undo hands it.</summary>
    private sealed class OrderCapturingStep : IOnboardingStep
    {
        public string Name => "capture";

        public OnboardingOrder? Undone { get; private set; }

        public IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming) => new[] { "capture" };

        public IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming) => new[] { "captured" };

        public string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created) => null;

        public void Undo(OnboardingOrder order, IReadOnlyList<string> created) => Undone = order;
    }

    private sealed record NoListingOutcome(string Plan, string Apply, int Writes, List<string> Calls);

    private sealed record ChangedOutcome(string ChangedApply, string ChangedPlan, string ChangedResume, string SameAgain, int WritesAfter, List<string> Recorded, OnboardingOrderRecord? Order);

    private sealed record CorrectedOutcome(List<bool> Planned, OnboardingResult Applied, OnboardingOrderRecord? Stored, string ChangedAgain, List<bool?> Resuming);

    private sealed record KeyOutcome(OnboardingResult Undone, OnboardingOrder? Seen, OnboardingOrder Expected, string Unknown, OnboardingUndoState? State);

    private sealed record HashOutcome(bool SameHash, bool AddressStored, bool NameChanges, bool ListingChanges, int Length);

    private sealed record UndoGateOutcome(string Refused, List<string> RefusedCalls, OnboardingResult Undone);

    private sealed record LiveOutcome(Dictionary<string, string> Refusals, Dictionary<string, int> Undos);

    private sealed record SourcesOutcome(OnboardingResult Undone, int BillingCalls, int MembershipCalls, LiveCheckSubject? Subject);
}
