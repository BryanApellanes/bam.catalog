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
/// <param name="Actor">Who ran it: the owner's account id.</param>
/// <param name="ContentHash">The order's <see cref="OnboardingOrder.ContentHash"/> when it ran.</param>
public sealed record OnboardingStepRecord(string OrderKey, string Step, OnboardingStepStatus Status, IReadOnlyList<string> Created, string? Failure, string Actor, string ContentHash);

/// <summary>Where an undo of an order stands. The ledger records each change before it happens.</summary>
public enum OnboardingUndoState
{
    /// <summary>No undo is under way.</summary>
    None,

    /// <summary>Undo is holding names, checking again and beginning removal in the claim store; nothing is removed yet, so a refusal gives the names back unless the claim store says removal started.</summary>
    Holding,

    /// <summary>Undo has started removing (recorded after every name's removal began in the claim store); from here the names stay held and only undo may continue.</summary>
    Removing,

    /// <summary>Undo finished. A corrected order for the same key may be applied.</summary>
    Undone,
}

/// <summary>The order the ledger keeps for a key, so undo needs only the key.</summary>
/// <param name="OrderKey">The order's key.</param>
/// <param name="ContentHash">The order's <see cref="OnboardingOrder.ContentHash"/>.</param>
/// <param name="NormalisedOrder">The order's <see cref="OnboardingOrder.Normalised"/> text.</param>
/// <param name="Actor">Who last applied or undid it: the owner's account id.</param>
/// <param name="UndoState">Where an undo stands.</param>
public sealed record OnboardingOrderRecord(string OrderKey, string ContentHash, string NormalisedOrder, string Actor, OnboardingUndoState UndoState)
{
    /// <summary>The undo under way: the id every claim-store call of one undo carries, so a rerun repeats the same calls. Null when none is under way.</summary>
    public string? UndoId { get; init; }
}
