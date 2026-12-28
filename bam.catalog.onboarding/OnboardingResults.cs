namespace Bam.Catalog.Onboarding;

/// <summary>What one step would change.</summary>
/// <param name="Step">The step's name.</param>
/// <param name="AlreadyApplied">True when the ledger has the step as applied, so apply would skip it.</param>
/// <param name="Changes">What it would change; empty when already applied.</param>
public sealed record PlannedStep(string Step, bool AlreadyApplied, IReadOnlyList<string> Changes);

/// <summary>Everything a run would change, in order. Making a plan changes nothing.</summary>
/// <param name="Steps">Each step's changes.</param>
public sealed record OnboardingPlan(IReadOnlyList<PlannedStep> Steps)
{
    /// <summary>What else the plan has to say, such as an undo of the order that is under way.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>What an apply or undo did.</summary>
/// <param name="Done">The steps applied (or undone) this time.</param>
/// <param name="Skipped">The steps already applied (or undone, or never applied) and so left alone.</param>
/// <param name="FailedStep">The step that failed, where the next run resumes; null when the run finished.</param>
/// <param name="Failure">Why it failed.</param>
public sealed record OnboardingResult(IReadOnlyList<string> Done, IReadOnlyList<string> Skipped, string? FailedStep, string? Failure)
{
    /// <summary>True when every step finished.</summary>
    public bool Finished => FailedStep is null;

    /// <summary>
    /// What else the run has to say: for an undo, every live source it asked and its answer ("not connected at this
    /// level" reads differently from "didn't answer"), and each name it left held for the customer.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>What the ledger holds for one order.</summary>
/// <param name="Order">The stored order, its hash, actor and undo state; null when nothing was applied.</param>
/// <param name="Steps">Each step's record, in step order.</param>
public sealed record OnboardingStatus(OnboardingOrderRecord? Order, IReadOnlyList<OnboardingStepRecord> Steps);
