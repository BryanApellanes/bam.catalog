namespace Bam.Catalog.Onboarding;

/// <summary>
/// Remembers what each run did, by whom and for which order contents, so a failed run resumes where it stopped and
/// undo, given only the order key, knows what to take back (threeheadz-tracker#94, revision 13, Where a run executes).
/// Every write throws when the store refuses it.
/// </summary>
public interface IOnboardingLedger
{
    /// <summary>Records a step's state, replacing what was recorded for that order and step.</summary>
    /// <param name="record">The record.</param>
    void Record(OnboardingStepRecord record);

    /// <summary>Finds what was recorded for one step of an order.</summary>
    /// <param name="orderKey">The order's key.</param>
    /// <param name="step">The step's name.</param>
    /// <returns>The record, or null.</returns>
    OnboardingStepRecord? Find(string orderKey, string step);

    /// <summary>Finds every step recorded for an order.</summary>
    /// <param name="orderKey">The order's key.</param>
    /// <returns>The records.</returns>
    IReadOnlyList<OnboardingStepRecord> Find(string orderKey);

    /// <summary>Records the order itself (its normalised contents, hash, actor and undo state), replacing what was recorded for its key.</summary>
    /// <param name="record">The record.</param>
    void RecordOrder(OnboardingOrderRecord record);

    /// <summary>Removes every step recorded for an order, so a corrected order starts from no records.</summary>
    /// <param name="orderKey">The order's key.</param>
    void ClearSteps(string orderKey);

    /// <summary>Finds the order recorded for a key.</summary>
    /// <param name="orderKey">The order's key.</param>
    /// <returns>The record, or null.</returns>
    OnboardingOrderRecord? FindOrder(string orderKey);
}
