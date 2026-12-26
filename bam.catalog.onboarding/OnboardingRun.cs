using System.Collections.Concurrent;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Runs the onboarding steps for an order, in order, recording each in the ledger (threeheadz-tracker#94, bamtk#518).
/// <see cref="Plan"/> changes nothing. <see cref="Apply"/> checks every remaining step before writing anything, skips
/// steps already applied and stops at the first failure, so the next apply resumes there; applying a finished order
/// again changes nothing. <see cref="Undo"/> walks the steps in reverse and takes back only what each recorded as
/// created. Only one apply or undo runs per order at a time in this process, which is the identity service, the only writer (revision 9).
/// </summary>
public sealed class OnboardingRun
{
    private static readonly ConcurrentDictionary<string, object> Locks = new ConcurrentDictionary<string, object>(StringComparer.Ordinal);

    private readonly IReadOnlyList<IOnboardingStep> _steps;
    private readonly IOnboardingLedger _ledger;

    /// <summary>Makes a run over the given steps.</summary>
    /// <param name="steps">The steps, in the order they apply.</param>
    /// <param name="ledger">Where each step's state is recorded.</param>
    public OnboardingRun(IEnumerable<IOnboardingStep> steps, IOnboardingLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(steps);
        _steps = steps.ToList();
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        List<string> duplicates = _steps.GroupBy(step => step.Name, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new ArgumentException($"Two steps share the name {string.Join(", ", duplicates)}; the ledger keys on it.", nameof(steps));
        }
    }

    /// <summary>The steps' names, in order.</summary>
    public IReadOnlyList<string> StepNames => _steps.Select(step => step.Name).ToList();

    /// <summary>Says what applying the order would change, changing nothing.</summary>
    /// <param name="order">The order.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="OnboardingRefusedException">A step can't apply the order.</exception>
    public OnboardingPlan Plan(OnboardingOrder order)
    {
        CheckOrder(order);
        List<PlannedStep> planned = new List<PlannedStep>();
        foreach (IOnboardingStep step in _steps)
        {
            bool applied = IsApplied(order, step);
            planned.Add(new PlannedStep(step.Name, applied, applied ? Array.Empty<string>() : step.Preview(order, IsResuming(order, step))));
        }
        return new OnboardingPlan(planned);
    }

    /// <summary>Applies the order, resuming where an earlier run stopped.</summary>
    /// <param name="order">The order.</param>
    /// <param name="actor">Who is running it: the signed-in owner's handle, recorded with every step.</param>
    /// <returns>What was applied, skipped, and where it stopped if it did.</returns>
    /// <exception cref="OnboardingRefusedException">A step can't apply the order, or the order changed since it was
    /// applied; nothing was written.</exception>
    public OnboardingResult Apply(OnboardingOrder order, string actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        lock (Locks.GetOrAdd(order?.Key ?? string.Empty, _ => new object()))
        {
            CheckOrder(order!);
            string hash = order!.ContentHash;
            List<IOnboardingStep> remaining = _steps.Where(step => !IsApplied(order, step)).ToList();

            // Every remaining step says yes before any of them writes, so a refusal changes nothing.
            foreach (IOnboardingStep step in remaining)
            {
                step.Preview(order, IsResuming(order, step));
            }

            List<string> done = new List<string>();
            List<string> skipped = _steps.Where(step => !remaining.Contains(step)).Select(step => step.Name).ToList();
            foreach (IOnboardingStep step in remaining)
            {
                OnboardingStepRecord? earlier = _ledger.Find(order.Key, step.Name);
                bool resuming = IsResuming(earlier);
                IReadOnlyList<string> before = resuming ? earlier!.Created : Array.Empty<string>();
                _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Started, before, null, actor, hash));
                try
                {
                    IReadOnlyList<string> created = step.Apply(order, resuming);
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Applied, Merge(before, created), null, actor, hash));
                    done.Add(step.Name);
                }
                catch (OnboardingStepException ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, Merge(before, ex.Created), ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message);
                }
                catch (Exception ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, before, ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message);
                }
            }
            return new OnboardingResult(done, skipped, null, null);
        }
    }

    /// <summary>
    /// Takes back what applying the order created, last step first. Every step is asked first whether its undo may
    /// run, and one refusal changes nothing, so a customer that has gone live keeps everything. A step never applied,
    /// or already undone, is skipped; a failure stops the undo there, and running it again resumes.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="actor">Who is running it, recorded with every step undone.</param>
    /// <returns>What was undone, skipped, and where it stopped if it did.</returns>
    /// <exception cref="OnboardingRefusedException">A step's undo may not run, or the order changed; nothing was undone.</exception>
    public OnboardingResult Undo(OnboardingOrder order, string actor)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        lock (Locks.GetOrAdd(order.Key, _ => new object()))
        {
            RefuseAChangedOrder(order);
            List<string> refusals = new List<string>();
            foreach (IOnboardingStep step in _steps.AsEnumerable().Reverse())
            {
                OnboardingStepRecord? recorded = _ledger.Find(order.Key, step.Name);
                if (recorded is null || recorded.Status == OnboardingStepStatus.Undone)
                {
                    continue;
                }
                string? refusal = step.CanUndo(order, recorded.Created);
                if (refusal is not null)
                {
                    refusals.Add($"{step.Name}: {refusal}");
                }
            }
            if (refusals.Count > 0)
            {
                throw new OnboardingRefusedException("Nothing was undone. " + string.Join(" ", refusals));
            }

            List<string> done = new List<string>();
            List<string> skipped = new List<string>();
            foreach (IOnboardingStep step in _steps.AsEnumerable().Reverse())
            {
                OnboardingStepRecord? record = _ledger.Find(order.Key, step.Name);
                if (record is null || record.Status == OnboardingStepStatus.Undone)
                {
                    skipped.Add(step.Name);
                    continue;
                }
                try
                {
                    step.Undo(order, record.Created);
                    _ledger.Record(record with { Status = OnboardingStepStatus.Undone, Failure = null, Actor = actor });
                    done.Add(step.Name);
                }
                catch (Exception ex)
                {
                    return new OnboardingResult(done, skipped, step.Name, ex.Message);
                }
            }
            return new OnboardingResult(done, skipped, null, null);
        }
    }

    // The order must say whether the customer may be listed, and a key already in the ledger must carry the same
    // contents: a changed order is a change to an existing customer, which this run doesn't do.
    private void CheckOrder(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Listing is null)
        {
            throw new OnboardingRefusedException("The order must say listed or unlisted: whether the customer agreed to appear in public certificate logs.");
        }
        RefuseAChangedOrder(order);
    }

    private void RefuseAChangedOrder(OnboardingOrder order)
    {
        string hash = order.ContentHash;
        if (_ledger.Find(order.Key).Any(record => record.ContentHash != hash))
        {
            throw new OnboardingRefusedException($"The order {order.Key} changed since it was applied. Use the change commands for an existing customer.");
        }
    }

    private bool IsApplied(OnboardingOrder order, IOnboardingStep step) =>
        _ledger.Find(order.Key, step.Name)?.Status == OnboardingStepStatus.Applied;

    private bool IsResuming(OnboardingOrder order, IOnboardingStep step) => IsResuming(_ledger.Find(order.Key, step.Name));

    private static bool IsResuming(OnboardingStepRecord? record) =>
        record is not null && record.Status is OnboardingStepStatus.Started or OnboardingStepStatus.Failed;

    private static IReadOnlyList<string> Merge(IReadOnlyList<string> before, IReadOnlyList<string> created) =>
        before.Concat(created ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();
}
