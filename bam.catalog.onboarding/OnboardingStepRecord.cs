namespace Bam.Catalog.Onboarding;

/// <summary>Where a step of a run stands.</summary>
public enum OnboardingStepStatus
{
    /// <summary>Apply started and hasn't finished: a crash, or a failure that wasn't recorded.</summary>
    Started,

    /// <summary>Apply finished.</summary>
    Applied,

    /// <summary>Apply failed; the record says what it had created.</summary>
    Failed,

    /// <summary>Undo took back what the step created.</summary>
    Undone,
}

/// <summary>What the ledger remembers about one step of one order. It holds handles and host names, never secrets.</summary>
/// <param name="OrderKey">The order's <see cref="OnboardingOrder.Key"/>.</param>
/// <param name="Step">The step's <see cref="IOnboardingStep.Name"/>.</param>
/// <param name="Status">Where the step stands.</param>
/// <param name="Created">What the step created.</param>
/// <param name="Failure">Why it failed, when it did.</param>
/// <param name="Actor">Who ran it: the signed-in owner's handle.</param>
/// <param name="ContentHash">The order's <see cref="OnboardingOrder.ContentHash"/> when it ran.</param>
public sealed record OnboardingStepRecord(string OrderKey, string Step, OnboardingStepStatus Status, IReadOnlyList<string> Created, string? Failure, string Actor, string ContentHash);
