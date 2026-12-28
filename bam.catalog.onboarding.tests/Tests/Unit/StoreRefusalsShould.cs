using Bam.Data.Repositories;
using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// A write the store refuses stops the run (bam.catalog#7 review round 1). A Bam.Data <see cref="DaoRepository"/>
/// answers a refused create or update with null and a refused delete with false, never throwing, so every caller checks.
/// Over SQLite, with a trigger refusing one kind of write on one table at a time: the run that met the refusal doesn't
/// report finished, nothing is removed unless "removal started" was stored, and a finished undo leaves nothing behind.
/// </summary>
[UnitTestMenu("Store refusals Should", Selector = "storerefusals")]
public class StoreRefusalsShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Full = OnboardingStores.Contoso with
    {
        Applications = new[] { "identity", "site-host" },
        Brands = new[] { new OnboardingBrand { Handle = "fourthcoffee", Name = "Fourth Coffee", Applications = new[] { "identity" } } },
        CustomerDomains = new[] { new OnboardingCustomerDomain("www.contoso.com", "site-host") },
    };

    [UnitTest]
    public void StopWhenTheStoreRefusesAWrite()
    {
        When.A<StoreRefusalsShould>("applies and undoes contoso over SQLite while each table refuses each kind of write in turn", () => this, _ =>
        {
            List<RefusalCase> cases = new List<RefusalCase>
            {
                new RefusalCase(typeof(OnboardingOrderData), "INSERT", "apply"),
                new RefusalCase(typeof(OnboardingOrderData), "UPDATE", "undo"),
                new RefusalCase(typeof(OnboardingStepData), "INSERT", "apply"),
                new RefusalCase(typeof(OnboardingStepData), "UPDATE", "apply"),
                new RefusalCase(typeof(ListingAnswerData), "INSERT", "apply"),
                new RefusalCase(typeof(ListingAnswerData), "DELETE", "undo"),
                new RefusalCase(typeof(BrandData), "INSERT", "apply"),
                new RefusalCase(typeof(BrandData), "DELETE", "undo"),
                new RefusalCase(typeof(HostData), "INSERT", "apply"),
                new RefusalCase(typeof(HostData), "DELETE", "undo"),
                new RefusalCase(typeof(DomainProofData), "INSERT", "apply"),
                new RefusalCase(typeof(DomainProofData), "DELETE", "undo"),
            };
            List<RefusalLine> lines = new List<RefusalLine>();
            foreach (RefusalCase refusal in cases)
            {
                DaoRepository store = OnboardingStores.Sqlite($"refuse-{refusal.Type.Name}-{refusal.Operation}");
                OnboardingStores.Refuse(store, refusal.Type, refusal.Operation);
                MemoryOrganizations profiles = new MemoryOrganizations();
                OnboardingRun run = OnboardingStores.Run(profiles, store, new MemoryNameClaims(), OnboardingLiveSources.None);
                RunAnswer applied = Answer(() => run.Apply(Full, "owner"));
                int afterApply = Made(store, profiles);
                RunAnswer undone = Answer(() => run.Undo(Full.Key, "owner"));
                OnboardingUndoState? state = new RepositoryOnboardingLedger(store).FindOrder(Full.Key)?.UndoState;
                lines.Add(new RefusalLine($"{refusal.Type.Name} {refusal.Operation}", refusal.MetBy, applied, undone, afterApply, Made(store, profiles), state));
            }
            return new RefusalsOutcome(lines);
        })
        .TheTest
        .ShouldPass<RefusalsOutcome>((because, outcome) =>
        {
            foreach (RefusalLine line in outcome.Lines)
            {
                string said = $"{line.Case}: apply {line.Applied.Said}; undo {line.Undone.Said}; ledger {line.State?.ToString() ?? "none"}; {line.MadeAfterApply} made, {line.MadeAfterUndo} left";
                RunAnswer met = line.MetBy == "apply" ? line.Applied : line.Undone;
                because.ItsTrue($"the {line.MetBy} that met the refusal doesn't report finished ({said})", !met.Finished);
                because.ItsTrue($"nothing is removed unless removal started was stored ({said})", line.State is OnboardingUndoState.Removing or OnboardingUndoState.Undone || line.MadeAfterUndo == line.MadeAfterApply);
                because.ItsTrue($"an undo that reports finished leaves nothing ({said})", !line.Undone.Finished || line.MadeAfterUndo == 0);
            }
            because.ItsTrue("every case ran", outcome.Lines.Count == 12);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportAChangedListingAnswerTheStoreRefused()
    {
        When.A<StoreRefusalsShould>("records contoso as listed, then as unlisted while SQLite refuses updates to listing answers", () => this, _ =>
        {
            DaoRepository store = OnboardingStores.Sqlite("refuse-answer-update");
            RepositoryListingAnswers answers = new RepositoryListingAnswers(store);
            string tenant = Bam.Protocol.Claims.TenantIds.New();
            answers.Record(new ListingAnswerData { TenantId = tenant, Answer = nameof(OnboardingListing.Listed), RecordedBy = "owner", RecordedUtc = DateTime.UtcNow, Reference = "email" });
            OnboardingStores.Refuse(store, typeof(ListingAnswerData), "UPDATE");
            string changed = OnboardingStores.Catch(() => answers.Record(new ListingAnswerData { TenantId = tenant, Answer = nameof(OnboardingListing.Unlisted), RecordedBy = "owner", RecordedUtc = DateTime.UtcNow }));
            return new AnswerOutcome(changed, answers.Read(tenant));
        })
        .TheTest
        .ShouldPass<AnswerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the refused change is reported ({outcome.Changed})", outcome.Changed.StartsWith("InvalidOperationException: The store refused the changed listing answer (Unlisted); the stored answer is still Listed", StringComparison.Ordinal));
            because.ItsTrue($"and the stored answer is unchanged ({outcome.Stored})", outcome.Stored == OnboardingListing.Listed);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static int Made(DaoRepository store, MemoryOrganizations profiles) =>
        store.RetrieveAll<HostData>().Count() + store.RetrieveAll<BrandData>().Count() + store.RetrieveAll<ListingAnswerData>().Count() + store.RetrieveAll<DomainProofData>().Count()
        + (profiles.FindOrganizationByHandle("contoso") is null ? 0 : 1);

    private static RunAnswer Answer(Func<OnboardingResult> run)
    {
        try
        {
            OnboardingResult result = run();
            return new RunAnswer(result.Finished, result.Finished ? "finished" : $"stopped at {result.FailedStep}: {result.Failure}");
        }
        catch (Exception ex)
        {
            return new RunAnswer(false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private sealed record RefusalCase(Type Type, string Operation, string MetBy);

    private sealed record RunAnswer(bool Finished, string Said);

    private sealed record RefusalLine(string Case, string MetBy, RunAnswer Applied, RunAnswer Undone, int MadeAfterApply, int MadeAfterUndo, OnboardingUndoState? State);

    private sealed record RefusalsOutcome(List<RefusalLine> Lines);

    private sealed record AnswerOutcome(string Changed, OnboardingListing Stored);
}
