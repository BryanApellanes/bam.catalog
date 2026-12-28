using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

[UnitTestMenu("OnboardingRun Should", Selector = "onboardrun")]
public class OnboardingRunShould : UnitTestMenuContainer
{
    private static readonly OnboardingOrder Contoso = new OnboardingOrder { Listing = OnboardingListing.Listed, OrganizationHandle = "contoso", Name = "Contoso", Applications = new[] { "identity" } };

    [UnitTest]
    public void PlanWithoutChangingAnything()
    {
        When.A<OnboardingRunShould>("plans three steps and writes nothing (bamtk#518)", () => this, _ =>
        {
            List<string> calls = new List<string>();
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(Steps(calls), ledger);
            OnboardingPlan plan = run.Plan(Contoso);
            return new PlanOutcome(plan.Steps.Select(step => step.Step + "=" + string.Join(";", step.Changes)).ToList(), calls, ledger.Writes);
        })
        .TheTest
        .ShouldPass<PlanOutcome>((because, outcome) =>
        {
            because.ItsTrue($"each step says what it would change ({string.Join(" ", outcome.Steps)})", outcome.Steps.SequenceEqual(new[] { "one=change one", "two=change two", "three=change three" }));
            because.ItsTrue($"only previews ran ({string.Join(", ", outcome.Calls)})", outcome.Calls.All(call => call.StartsWith("preview ", StringComparison.Ordinal)));
            because.ItsTrue("the ledger wasn't written", outcome.LedgerWrites == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ChangeNothingTheSecondTime()
    {
        When.A<OnboardingRunShould>("applies an order twice", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = Steps(calls);
            OnboardingRun run = new OnboardingRun(steps, new MemoryOnboardingLedger());
            OnboardingResult first = run.Apply(Contoso, "owner");
            int appliesAfterFirst = steps.Sum(step => step.Applies);
            OnboardingResult second = run.Apply(Contoso, "owner");
            OnboardingPlan plan = run.Plan(Contoso);
            return new TwiceOutcome(first, second, appliesAfterFirst, steps.Sum(step => step.Applies), plan.Steps.All(step => step.AlreadyApplied && step.Changes.Count == 0));
        })
        .TheTest
        .ShouldPass<TwiceOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the first apply ran every step ({string.Join(",", outcome.First.Done)})", outcome.First.Finished && outcome.First.Done.SequenceEqual(new[] { "one", "two", "three" }));
            because.ItsTrue($"the second applied nothing and skipped every step ({string.Join(",", outcome.Second.Skipped)})", outcome.Second.Finished && outcome.Second.Done.Count == 0 && outcome.Second.Skipped.Count == 3);
            because.ItsTrue($"no step's Apply ran again ({outcome.AppliesAfterFirst} then {outcome.AppliesAfterSecond})", outcome.AppliesAfterFirst == 3 && outcome.AppliesAfterSecond == 3);
            because.ItsTrue("and the plan says every step is already applied", outcome.PlanAllApplied);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ResumeAtTheStepThatFailed()
    {
        When.A<OnboardingRunShould>("fails once at each step in turn and resumes there", () => this, _ =>
        {
            List<string> lines = new List<string>();
            for (int failing = 0; failing < 3; failing++)
            {
                List<string> calls = new List<string>();
                List<RecordingStep> steps = Steps(calls);
                steps[failing].FailTimes = 1;
                OnboardingRun run = new OnboardingRun(steps, new MemoryOnboardingLedger());
                OnboardingResult first = run.Apply(Contoso, "owner");
                OnboardingResult second = run.Apply(Contoso, "owner");
                lines.Add($"{first.FailedStep}|{string.Join(",", first.Done)}|{string.Join(",", second.Done)}|{string.Join(",", second.Skipped)}|{string.Join(",", steps.Select(step => step.Applies))}|{steps[failing].LastResuming}");
            }
            return new ResumeOutcome(lines);
        })
        .TheTest
        .ShouldPass<ResumeOutcome>((because, outcome) =>
        {
            because.ItsTrue($"failing at one: stops there, then runs all three, retrying one as a resume ({outcome.Lines[0]})", outcome.Lines[0] == "one||one,two,three||2,1,1|True");
            because.ItsTrue($"failing at two: one is kept, two resumes ({outcome.Lines[1]})", outcome.Lines[1] == "two|one|two,three|one|1,2,1|True");
            because.ItsTrue($"failing at three: one and two are kept, three resumes ({outcome.Lines[2]})", outcome.Lines[2] == "three|one,two|three|one,two|1,1,2|True");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseBeforeAnyStepWrites()
    {
        When.A<OnboardingRunShould>("has the last step refuse the order", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = Steps(calls);
            steps[2].Refuse = true;
            MemoryOnboardingLedger ledger = new MemoryOnboardingLedger();
            OnboardingRun run = new OnboardingRun(steps, ledger);
            string refused = OnboardingStores.Catch(() => run.Apply(Contoso, "owner"));
            return new RefuseOutcome(refused, steps.Sum(step => step.Applies), ledger.Writes);
        })
        .TheTest
        .ShouldPass<RefuseOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the apply is refused with the step's reason ({outcome.Refused})", outcome.Refused == "OnboardingRefusedException: three refuses");
            because.ItsTrue("no step applied anything", outcome.Applies == 0);
            because.ItsTrue("and nothing was recorded", outcome.LedgerWrites == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void UndoInReverseOnlyWhatWasMade()
    {
        When.A<OnboardingRunShould>("applies, fails part-way in step three, then undoes twice", () => this, _ =>
        {
            List<string> calls = new List<string>();
            List<RecordingStep> steps = Steps(calls);
            steps[2].FailTimes = 1;
            steps[2].FailWithPartial = true;
            OnboardingRun run = new OnboardingRun(steps, new MemoryOnboardingLedger());
            run.Apply(Contoso, "owner");
            calls.Clear();
            OnboardingResult undo = run.Undo(Contoso.Key, "owner");
            List<string> undoCalls = calls.ToList();
            OnboardingResult again = run.Undo(Contoso.Key, "owner");
            OnboardingResult reapplied = run.Apply(Contoso, "owner");
            return new UndoOutcome(undo, undoCalls, steps.Select(step => string.Join(";", step.LastUndone ?? Array.Empty<string>())).ToList(), again, reapplied, steps[0].LastResuming);
        })
        .TheTest
        .ShouldPass<UndoOutcome>((because, outcome) =>
        {
            because.ItsTrue($"undo ran last step first ({string.Join(", ", outcome.UndoCalls)})", outcome.UndoCalls.Where(call => call.StartsWith("undo ", StringComparison.Ordinal)).SequenceEqual(new[] { "undo three", "undo two", "undo one" }));
            because.ItsTrue($"each step got only what it recorded, the failed one its partial work ({string.Join(" ", outcome.Undone)})", outcome.Undone.SequenceEqual(new[] { "one:made", "two:made", "three:partial" }));
            because.ItsTrue("the first undo finished", outcome.Undo.Finished && outcome.Undo.Done.Count == 3);
            because.ItsTrue($"a second undo finds nothing to do ({string.Join(",", outcome.Again.Skipped)})", outcome.Again.Finished && outcome.Again.Done.Count == 0 && outcome.Again.Skipped.Count == 3);
            because.ItsTrue("an order can be applied fresh after an undo, not as a resume", outcome.Reapplied.Finished && outcome.Reapplied.Done.Count == 3 && outcome.ResumingAfterUndo == false);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RefuseTwoStepsWithOneName()
    {
        When.A<OnboardingRunShould>("is given two steps named one", () => this, _ =>
        {
            List<string> calls = new List<string>();
            return OnboardingStores.Catch(() => new OnboardingRun(new[] { new RecordingStep("one", calls), new RecordingStep("one", calls) }, new MemoryOnboardingLedger()));
        })
        .TheTest
        .ShouldPass<string>((because, refused) =>
        {
            because.ItsTrue($"the run refuses, because the ledger keys on the name ({refused})", refused.StartsWith("ArgumentException: Two steps share the name one", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static List<RecordingStep> Steps(List<string> calls) =>
        new List<RecordingStep> { new RecordingStep("one", calls), new RecordingStep("two", calls), new RecordingStep("three", calls) };

    private sealed record PlanOutcome(List<string> Steps, List<string> Calls, int LedgerWrites);

    private sealed record TwiceOutcome(OnboardingResult First, OnboardingResult Second, int AppliesAfterFirst, int AppliesAfterSecond, bool PlanAllApplied);

    private sealed record ResumeOutcome(List<string> Lines);

    private sealed record RefuseOutcome(string Refused, int Applies, int LedgerWrites);

    private sealed record UndoOutcome(OnboardingResult Undo, List<string> UndoCalls, List<string> Undone, OnboardingResult Again, OnboardingResult Reapplied, bool? ResumingAfterUndo);
}
