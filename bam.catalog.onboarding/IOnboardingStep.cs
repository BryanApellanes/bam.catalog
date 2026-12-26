namespace Bam.Catalog.Onboarding;

/// <summary>
/// One part of setting up a customer. A step previews what it would change without changing anything, applies it,
/// and undoes only what it recorded as created.
/// </summary>
public interface IOnboardingStep
{
    /// <summary>The step's name, which is its key in the ledger: keep it stable.</summary>
    string Name { get; }

    /// <summary>
    /// Says what <see cref="Apply"/> would change, changing nothing. Throws <see cref="OnboardingRefusedException"/>
    /// when the order can't be applied, so a run refuses before anything is written.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="resuming">True when an earlier attempt at this step started and didn't finish.</param>
    /// <returns>One line per change.</returns>
    IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming);

    /// <summary>
    /// Makes the change. Applying a change that's already in place is a check, not a repeat. On failure, throw
    /// <see cref="OnboardingStepException"/> carrying whatever was created, so undo can take it back.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="resuming">True when an earlier attempt at this step started and didn't finish, so something it
    /// made may already be there.</param>
    /// <returns>What was created: handles and host names, never secret values.</returns>
    IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming);

    /// <summary>
    /// Says whether <see cref="Undo"/> may run, changing nothing. The run asks every step before undoing any, so a
    /// customer that has gone live loses nothing (threeheadz-tracker#94, revision 9).
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="created">What the step recorded.</param>
    /// <returns>Null when the undo may run, otherwise why not.</returns>
    string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created);

    /// <summary>Takes back what <see cref="Apply"/> recorded as created, and nothing else.</summary>
    /// <param name="order">The order.</param>
    /// <param name="created">What the step recorded.</param>
    void Undo(OnboardingOrder order, IReadOnlyList<string> created);
}
