namespace Bam.Catalog.Onboarding;

/// <summary>Remembers what each run did, so a failed run resumes where it stopped and undo knows what to take back.</summary>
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
}
