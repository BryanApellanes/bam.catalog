using System.Collections.Concurrent;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Runs the onboarding steps for an order, in order, recording each in the ledger with the actor and the order's
/// contents (threeheadz-tracker#94, revision 13; bamtk#518). <see cref="Plan"/> changes nothing. <see cref="Apply"/>
/// checks every remaining step before writing anything, skips steps already applied and stops at the first failure,
/// so the next apply resumes there; applying a finished order again changes nothing, and applying the same key with
/// different contents is refused unless the order was undone. <see cref="Undo"/> takes only the order key: it checks
/// every step and every live source, holds the order's names, checks again, and only then removes what each step
/// recorded, last step first. Only one apply or undo runs per order at a time in this process, which is the identity
/// service, the only writer.
/// </summary>
public sealed class OnboardingRun
{
    /// <summary>The refusal for an order key applied or resumed with different contents.</summary>
    public const string ChangedOrderRefusal = "This order changed since it was applied. Use the change commands for an existing customer.";

    private static readonly ConcurrentDictionary<string, object> Locks = new ConcurrentDictionary<string, object>(StringComparer.Ordinal);

    private readonly IReadOnlyList<IOnboardingStep> _steps;
    private readonly IOnboardingLedger _ledger;
    private readonly IReadOnlyList<ILiveCheck> _liveChecks;
    private readonly OnboardingLiveSources _liveSources;

    /// <summary>Makes a run over the given steps, with no live checks.</summary>
    /// <param name="steps">The steps, in the order they apply.</param>
    /// <param name="ledger">Where each step's state is recorded.</param>
    public OnboardingRun(IEnumerable<IOnboardingStep> steps, IOnboardingLedger ledger)
        : this(steps, ledger, Array.Empty<ILiveCheck>(), OnboardingLiveSources.None)
    {
    }

    /// <summary>Makes a run over the given steps.</summary>
    /// <param name="steps">The steps, in the order they apply.</param>
    /// <param name="ledger">Where each step's state is recorded.</param>
    /// <param name="liveChecks">The registered live checks undo asks.</param>
    /// <param name="liveSources">Which live sources the level's settings say exist.</param>
    public OnboardingRun(IEnumerable<IOnboardingStep> steps, IOnboardingLedger ledger, IEnumerable<ILiveCheck> liveChecks, OnboardingLiveSources liveSources)
    {
        ArgumentNullException.ThrowIfNull(steps);
        _steps = steps.ToList();
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _liveChecks = (liveChecks ?? throw new ArgumentNullException(nameof(liveChecks))).ToList();
        _liveSources = liveSources ?? throw new ArgumentNullException(nameof(liveSources));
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
    /// <exception cref="OnboardingRefusedException">A step can't apply the order, or the order changed.</exception>
    public OnboardingPlan Plan(OnboardingOrder order)
    {
        OnboardingOrderRecord? stored = CheckOrder(order);
        bool fresh = stored?.UndoState == OnboardingUndoState.Undone;
        List<PlannedStep> planned = new List<PlannedStep>();
        foreach (IOnboardingStep step in _steps)
        {
            bool applied = !fresh && IsApplied(order, step);
            planned.Add(new PlannedStep(step.Name, applied, applied ? Array.Empty<string>() : step.Preview(order, !fresh && IsResuming(order, step))));
        }
        return new OnboardingPlan(planned);
    }

    /// <summary>Applies the order, resuming where an earlier run stopped.</summary>
    /// <param name="order">The order.</param>
    /// <param name="actor">Who is running it: the owner's account id, recorded with every step.</param>
    /// <returns>What was applied, skipped, and where it stopped if it did.</returns>
    /// <exception cref="OnboardingRefusedException">A step can't apply the order, the order changed since it was
    /// applied, or an undo of it is unfinished; nothing was written.</exception>
    public OnboardingResult Apply(OnboardingOrder order, string actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentNullException.ThrowIfNull(order);
        lock (Locks.GetOrAdd(order.Key, _ => new object()))
        {
            OnboardingOrderRecord? stored = CheckOrder(order);
            List<string> notes = new List<string>();
            if (stored is not null && stored.UndoState == OnboardingUndoState.Removing)
            {
                throw new OnboardingRefusedException($"An undo of {order.Key} is unfinished. Run undo again to finish it.");
            }
            if (stored is not null && stored.UndoState == OnboardingUndoState.Holding)
            {
                // A crash between undo's holds and its unholds: finish it by giving the names back.
                OnboardingOrder storedOrder = OnboardingOrder.FromNormalised(stored.NormalisedOrder);
                notes.AddRange(UnholdAll(storedOrder, Active(order.Key)));
                stored = stored with { UndoState = OnboardingUndoState.None, Actor = actor };
                _ledger.RecordOrder(stored);
            }
            bool fresh = stored?.UndoState == OnboardingUndoState.Undone;
            OnboardingOrder applying = order with { AppliedBy = actor };
            string hash = order.ContentHash;
            List<IOnboardingStep> remaining = _steps.Where(step => fresh || !IsApplied(order, step)).ToList();

            // Every remaining step says yes before any of them writes, so a refusal changes nothing.
            foreach (IOnboardingStep step in remaining)
            {
                step.Preview(applying, !fresh && IsResuming(order, step));
            }

            if (remaining.Count > 0 && (stored is null || stored.ContentHash != hash || stored.UndoState != OnboardingUndoState.None))
            {
                _ledger.RecordOrder(new OnboardingOrderRecord(order.Key, hash, order.Normalised, actor, OnboardingUndoState.None));
            }

            List<string> done = new List<string>();
            List<string> skipped = _steps.Where(step => !remaining.Contains(step)).Select(step => step.Name).ToList();
            foreach (IOnboardingStep step in remaining)
            {
                OnboardingStepRecord? earlier = fresh ? null : _ledger.Find(order.Key, step.Name);
                bool resuming = IsResuming(earlier);
                IReadOnlyList<string> before = resuming ? earlier!.Created : Array.Empty<string>();
                _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Started, before, null, actor, hash));
                try
                {
                    IReadOnlyList<string> created = step.Apply(applying, resuming);
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Applied, Merge(before, created), null, actor, hash));
                    done.Add(step.Name);
                }
                catch (OnboardingStepException ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, Merge(before, ex.Created), ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
                catch (Exception ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, before, ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
            }
            return new OnboardingResult(done, skipped, null, null) { Notes = notes };
        }
    }

    /// <summary>
    /// Takes back what applying the order created, given only its key: the ledger keeps the order. It asks every step
    /// whether its undo may run and every live source whether the customer is live, and refuses on any no, yes or
    /// can't-tell, changing nothing. It then holds the order's names for the same customer, and checks again; a
    /// refused hold or a second-check refusal gives the names back with <c>Unhold</c>. Only then does it record its
    /// first removal and remove what each step recorded, last step first. The names stay held, so a corrected order
    /// can take them back. A failure stops the undo there, and running it again resumes.
    /// </summary>
    /// <param name="orderKey">The order's key, such as <c>contoso@dev</c>.</param>
    /// <param name="actor">Who is running it, recorded with every step undone.</param>
    /// <returns>What was undone, skipped, where it stopped if it did, and notes naming every source asked and every name held.</returns>
    /// <exception cref="OnboardingRefusedException">Nothing was recorded for the key, or the undo may not run; nothing was removed.</exception>
    public OnboardingResult Undo(string orderKey, string actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        lock (Locks.GetOrAdd(orderKey, _ => new object()))
        {
            OnboardingOrderRecord stored = _ledger.FindOrder(orderKey) ?? throw new OnboardingRefusedException($"Nothing has been applied for {orderKey}.");
            OnboardingOrder order = OnboardingOrder.FromNormalised(stored.NormalisedOrder);
            List<(IOnboardingStep Step, OnboardingStepRecord Record)> active = Active(orderKey);
            List<string> notes = new List<string>();

            if (stored.UndoState != OnboardingUndoState.Removing)
            {
                // First check, before anything is held: most refusals hold nothing.
                Checked first = Check(order, active);
                notes.AddRange(first.Notes);
                if (first.Refusals.Count > 0)
                {
                    throw Refused(first);
                }
                if (active.Count == 0)
                {
                    return new OnboardingResult(Array.Empty<string>(), _steps.Select(step => step.Name).ToList(), null, null) { Notes = notes };
                }

                _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Holding, Actor = actor });
                List<string> held = new List<string>();
                foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
                {
                    if (step is INameHoldingStep holding)
                    {
                        NameHoldOutcome outcome = holding.HoldNames(order, record.Created);
                        held.AddRange(outcome.Held);
                        if (outcome.Refusal is not null)
                        {
                            UnholdAll(order, active);
                            _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.None, Actor = actor });
                            throw new OnboardingRefusedException($"Nothing was undone. {step.Name}: {outcome.Refusal}. Every name was given back.");
                        }
                    }
                }

                // Second check, with the names held: a mark or a live source that arrived in between still refuses.
                Checked second = Check(order, active);
                if (second.Refusals.Count > 0)
                {
                    UnholdAll(order, active);
                    _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.None, Actor = actor });
                    throw new OnboardingRefusedException(Refused(second).Message + " Every name was given back.");
                }

                // The first removal is recorded before it happens: from here Unhold is refused.
                _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Removing, Actor = actor });
                notes.AddRange(held.Select(name => $"{name}: held for this customer."));
            }

            List<string> done = new List<string>();
            List<string> skipped = new List<string>();
            foreach (IOnboardingStep step in _steps.AsEnumerable().Reverse())
            {
                OnboardingStepRecord? record = _ledger.Find(orderKey, step.Name);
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
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
            }
            _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Undone, Actor = actor });
            return new OnboardingResult(done, skipped, null, null) { Notes = notes };
        }
    }

    /// <summary>What the ledger holds for an order: the stored order and each step's record.</summary>
    /// <param name="orderKey">The order's key.</param>
    /// <returns>The status.</returns>
    public OnboardingStatus Status(string orderKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderKey);
        return new OnboardingStatus(_ledger.FindOrder(orderKey), _steps.Select(step => _ledger.Find(orderKey, step.Name)).Where(record => record is not null).Select(record => record!).ToList());
    }

    private sealed record Checked(IReadOnlyList<string> Refusals, IReadOnlyList<string> Notes);

    private static OnboardingRefusedException Refused(Checked check) =>
        new OnboardingRefusedException("Nothing was undone. " + string.Join(" ", check.Refusals) + (check.Notes.Count > 0 ? " Sources asked: " + string.Join("; ", check.Notes) + "." : string.Empty));

    // Asks every step that applied, last first, and every live source.
    private Checked Check(OnboardingOrder order, List<(IOnboardingStep Step, OnboardingStepRecord Record)> active)
    {
        List<string> refusals = new List<string>();
        List<string> notes = new List<string>();
        foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
        {
            string? refusal = step.CanUndo(order, record.Created);
            if (refusal is not null)
            {
                refusals.Add($"{step.Name}: {refusal}");
            }
        }
        LiveCheckSubject subject = new LiveCheckSubject(order.Key, order.OrganizationHandle, active.Select(item => OnboardingCreated.Tenant(item.Record.Created)).FirstOrDefault(tenant => tenant is not null));
        HashSet<string> notConnected = new HashSet<string>(_liveSources.NotAtThisLevel ?? Array.Empty<string>(), StringComparer.Ordinal);
        List<string> sources = (_liveSources.AtThisLevel ?? Array.Empty<string>()).Concat(_liveSources.NotAtThisLevel ?? Array.Empty<string>()).Concat(_liveChecks.Select(check => check.Source)).Distinct(StringComparer.Ordinal).ToList();
        foreach (string source in sources)
        {
            if (notConnected.Contains(source))
            {
                notes.Add($"{source}: not connected at this level");
                continue;
            }
            ILiveCheck? check = _liveChecks.FirstOrDefault(candidate => candidate.Source == source);
            if (check is null)
            {
                notes.Add($"{source}: didn't answer");
                refusals.Add($"{source} didn't answer, so the customer may be live.");
                continue;
            }
            LiveAnswer answer;
            try
            {
                answer = check.Check(subject);
            }
            catch (Exception)
            {
                notes.Add($"{source}: didn't answer");
                refusals.Add($"{source} didn't answer, so the customer may be live.");
                continue;
            }
            switch (answer)
            {
                case LiveAnswer.No:
                    notes.Add($"{source}: not live");
                    break;
                case LiveAnswer.Yes:
                    notes.Add($"{source}: live");
                    refusals.Add($"{source} says the customer is live.");
                    break;
                default:
                    notes.Add($"{source}: can't tell");
                    refusals.Add($"{source} can't tell whether the customer is live.");
                    break;
            }
        }
        return new Checked(refusals, notes);
    }

    private List<string> UnholdAll(OnboardingOrder order, List<(IOnboardingStep Step, OnboardingStepRecord Record)> active)
    {
        List<string> notes = new List<string>();
        foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
        {
            if (step is INameHoldingStep holding)
            {
                holding.UnholdNames(order, record.Created);
                notes.Add($"{step.Name}: names given back.");
            }
        }
        return notes;
    }

    // The steps with something recorded and not yet undone, last step first.
    private List<(IOnboardingStep Step, OnboardingStepRecord Record)> Active(string orderKey)
    {
        List<(IOnboardingStep, OnboardingStepRecord)> active = new List<(IOnboardingStep, OnboardingStepRecord)>();
        foreach (IOnboardingStep step in _steps.AsEnumerable().Reverse())
        {
            OnboardingStepRecord? record = _ledger.Find(orderKey, step.Name);
            if (record is not null && record.Status != OnboardingStepStatus.Undone)
            {
                active.Add((step, record));
            }
        }
        return active;
    }

    // The order must say whether the customer may be listed, and a key already in the ledger must carry the same
    // contents, unless that order was undone: a changed order is a change to an existing customer.
    private OnboardingOrderRecord? CheckOrder(OnboardingOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Listing is null)
        {
            throw new OnboardingRefusedException("The order must say listed or unlisted: whether the customer agreed to appear in public certificate logs.");
        }
        OnboardingOrderRecord? stored = _ledger.FindOrder(order.Key);
        if (stored is not null && stored.UndoState != OnboardingUndoState.Undone && stored.ContentHash != order.ContentHash)
        {
            throw new OnboardingRefusedException(ChangedOrderRefusal);
        }
        if (stored is null && _ledger.Find(order.Key).Any(record => record.Status != OnboardingStepStatus.Undone && record.ContentHash != order.ContentHash))
        {
            throw new OnboardingRefusedException(ChangedOrderRefusal);
        }
        return stored;
    }

    private bool IsApplied(OnboardingOrder order, IOnboardingStep step) =>
        _ledger.Find(order.Key, step.Name)?.Status == OnboardingStepStatus.Applied;

    private bool IsResuming(OnboardingOrder order, IOnboardingStep step) => IsResuming(_ledger.Find(order.Key, step.Name));

    private static bool IsResuming(OnboardingStepRecord? record) =>
        record is not null && record.Status is OnboardingStepStatus.Started or OnboardingStepStatus.Failed;

    private static IReadOnlyList<string> Merge(IReadOnlyList<string> before, IReadOnlyList<string> created) =>
        before.Concat(created ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();
}
