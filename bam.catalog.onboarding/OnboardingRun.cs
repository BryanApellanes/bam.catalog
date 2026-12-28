using System.Collections.Concurrent;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Runs the onboarding steps for an order, in order, recording each in the ledger with the actor and the order's
/// contents (threeheadz-tracker#94, revision 13; bamtk#518). <see cref="Plan"/> changes nothing. <see cref="Apply"/>
/// checks every remaining step before writing anything, skips steps already applied and stops at the first failure,
/// so the next apply resumes there; applying a finished order again changes nothing, and applying the same key with
/// different contents is refused unless the order was undone. <see cref="Undo"/> takes only the order key: it checks
/// every step and every live source, holds the order's names, checks again, and only then removes what each step
/// recorded, last step first. Each step records what it's about to make before it makes it, so a run that stops
/// part-way leaves undo a record of everything that may exist; undo then reads the claim store for each recorded name
/// and acts only on the names it shows as this order's. Only one apply or undo runs per order at a time in this
/// process, which is the identity service, the only writer.
/// </summary>
public sealed class OnboardingRun
{
    /// <summary>The refusal for an order key applied or resumed with different contents.</summary>
    public const string ChangedOrderRefusal = "This order changed since it was applied. Use the change commands for an existing customer.";

    /// <summary>The refusal for an order with the key of one whose undo is unfinished, but with different contents.</summary>
    public const string UnfinishedUndoRefusal = "An undo of this order's key is unfinished. Finish the undo first: run undo again.";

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

        // Live sources fail closed: every registered check is asked, and the settings can't say two things at once.
        List<string> sharedSources = _liveChecks.GroupBy(check => check.Source, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (sharedSources.Count > 0)
        {
            throw new ArgumentException($"Two live checks share the source {string.Join(", ", sharedSources)}; undo would ask only one of them.", nameof(liveChecks));
        }
        IReadOnlyList<string> atThisLevel = _liveSources.AtThisLevel ?? Array.Empty<string>();
        IReadOnlyList<string> notAtThisLevel = _liveSources.NotAtThisLevel ?? Array.Empty<string>();
        List<string> both = atThisLevel.Intersect(notAtThisLevel, StringComparer.Ordinal).ToList();
        if (both.Count > 0)
        {
            throw new ArgumentException($"The live source {string.Join(", ", both)} is listed both at and not at this level.", nameof(liveSources));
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
        if (stored?.UndoState == OnboardingUndoState.Removing)
        {
            // Apply is refused until the undo finishes, so there's nothing to preview.
            return new OnboardingPlan(_steps.Select(step => new PlannedStep(step.Name, IsApplied(order, step), Array.Empty<string>())).ToList())
            {
                Notes = new[] { $"An undo of {order.Key} is under way and has begun removing. Run undo again to finish it; apply is refused until then." },
            };
        }
        bool fresh = stored?.UndoState == OnboardingUndoState.Undone;
        List<PlannedStep> planned = new List<PlannedStep>();
        foreach (IOnboardingStep step in _steps)
        {
            bool applied = !fresh && IsApplied(order, step);
            planned.Add(new PlannedStep(step.Name, applied, applied ? Array.Empty<string>() : Preview(step, order, fresh)));
        }
        List<string> notes = new List<string>();
        if (stored?.UndoState == OnboardingUndoState.Holding)
        {
            notes.Add($"An undo of {order.Key} is under way: it stopped while holding the names, before removing anything. Apply gives them back; undo carries on.");
        }
        return new OnboardingPlan(planned) { Notes = notes };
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
                // An undo stopped before it recorded "removal started": give the names back, unless the claim store
                // says its removal had begun, in which case only undo may finish it.
                OnboardingOrder storedOrder = OnboardingOrder.FromNormalised(stored.NormalisedOrder);
                GiveBack giveBack = GiveBackAll(storedOrder, Active(order.Key));
                if (giveBack.Problem == NameUndoProblem.RemovalStarted)
                {
                    _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Removing, Actor = actor });
                    throw new OnboardingRefusedException($"An undo of {order.Key} is unfinished. Run undo again to finish it.");
                }
                if (giveBack.Problem != NameUndoProblem.None)
                {
                    throw new OnboardingRefusedException($"An undo of {order.Key} stopped while holding names, and they couldn't all be given back: {giveBack.Detail}. Nothing was applied; run apply or undo again.");
                }
                notes.AddRange(giveBack.Notes);
                stored = stored with { UndoState = OnboardingUndoState.None, Actor = actor, UndoId = null };
                _ledger.RecordOrder(stored);
            }
            bool fresh = stored?.UndoState == OnboardingUndoState.Undone;
            OnboardingOrder applying = order with { AppliedBy = actor };
            string hash = order.ContentHash;
            List<IOnboardingStep> remaining = _steps.Where(step => fresh || !IsApplied(order, step)).ToList();

            // Every remaining step says yes before any of them writes, so a refusal changes nothing.
            foreach (IOnboardingStep step in remaining)
            {
                Preview(step, applying, fresh);
            }

            if (remaining.Count > 0 && (stored is null || stored.ContentHash != hash || stored.UndoState != OnboardingUndoState.None))
            {
                if (fresh)
                {
                    // A corrected order starts from no step records: the undone ones belong to the order it corrects.
                    _ledger.ClearSteps(order.Key);
                }
                _ledger.RecordOrder(new OnboardingOrderRecord(order.Key, hash, order.Normalised, actor, OnboardingUndoState.None));
            }

            List<string> done = new List<string>();
            List<string> skipped = _steps.Where(step => !remaining.Contains(step)).Select(step => step.Name).ToList();
            foreach (IOnboardingStep step in remaining)
            {
                OnboardingStepRecord? earlier = fresh ? null : _ledger.Find(order.Key, step.Name);
                bool resuming = IsResuming(earlier);
                IReadOnlyList<string> before = resuming ? earlier!.Created : Array.Empty<string>();
                // Recording Started, and each item the step is about to make, before the step writes it: a run that
                // stops anywhere leaves a record of everything that may exist, and undo settles each against the stores.
                StepJournal journal = new StepJournal(_ledger, new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Started, before, null, actor, hash));
                try
                {
                    IReadOnlyList<string> created = step is IJournaledStep journaled ? journaled.Apply(applying, resuming, journal) : step.Apply(applying, resuming);
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Applied, Merge(journal.Items, created), null, actor, hash));
                    done.Add(step.Name);
                }
                catch (OnboardingStepException ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, Merge(journal.Items, ex.Created), ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
                catch (Exception ex)
                {
                    _ledger.Record(new OnboardingStepRecord(order.Key, step.Name, OnboardingStepStatus.Failed, journal.Items, ex.Message, actor, hash));
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
            }
            return new OnboardingResult(done, skipped, null, null) { Notes = notes };
        }
    }

    /// <summary>
    /// Takes back what applying the order created, given only its key: the ledger keeps the order. In order:
    /// (1) it asks every step whether its undo may run and every live source whether the customer is live, and refuses
    /// on any no, yes or can't-tell, changing nothing; (2) it holds the order's names for the same customer under one
    /// undo id, which the ledger keeps; (3) it checks again, and a refusal gives the names back with <c>Unhold</c>;
    /// (4) it begins removal for every name in the claim store, then records "removal started"; (5) it removes what
    /// each step recorded, last step first; (6) it finishes the undo for every name this undo holds, and no other, so a
    /// corrected order can take them back. A step that stopped before its work was recorded as applied may name things
    /// it never made: each step removes only what is there and its tenant's, and a name the claim store doesn't show as
    /// this order's is left alone. A rerun repeats from the ledger with the same undo id; one that finds the ledger at
    /// removing begins removal again for every name this undo holds before it removes anything, since apply, or a run
    /// that stopped part-way through step 4, can leave some names still holding. If the claim store says removal already
    /// began (an earlier run died after step 4's calls but before the ledger heard), the first run's checks passed,
    /// so the undo records "removal started" and carries on removing. A claim store that doesn't answer stops the
    /// run with the outcome unknown, never read as a failure.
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
            List<string> asked = new List<string>();
            string undoId = stored.UndoState is OnboardingUndoState.Holding or OnboardingUndoState.Removing && !string.IsNullOrEmpty(stored.UndoId)
                ? stored.UndoId!
                : Guid.NewGuid().ToString("N");

            if (stored.UndoState != OnboardingUndoState.Removing)
            {
                bool removalStarted = false;

                // (1) First check, before anything is held: most refusals hold nothing.
                Checked first = Check(order, active);
                notes.AddRange(first.Notes);
                asked.AddRange(first.Notes);
                if (first.Refusals.Count > 0)
                {
                    if (stored.UndoState != OnboardingUndoState.Holding)
                    {
                        throw Refused(first);
                    }
                    // A rerun of an undo that stopped while holding: give back what it held.
                    removalStarted = GiveBackOrContinue(stored, order, active, actor, Refused(first).Message);
                }
                if (!removalStarted && active.Count == 0)
                {
                    // Nothing to take back (the run stopped before any step recorded anything): the order is undone,
                    // so a corrected order may be applied.
                    if (stored.UndoState != OnboardingUndoState.Undone)
                    {
                        _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Undone, Actor = actor, UndoId = null });
                    }
                    return new OnboardingResult(Array.Empty<string>(), _steps.Select(step => step.Name).ToList(), null, null) { Notes = FinishNotes(asked, orderKey, order, stored.UndoId) };
                }

                if (!removalStarted)
                {
                    // (2) Hold, recording the undo id first so a rerun repeats the same calls.
                    stored = stored with { UndoState = OnboardingUndoState.Holding, Actor = actor, UndoId = undoId };
                    _ledger.RecordOrder(stored);
                    List<string> held = new List<string>();
                    foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
                    {
                        if (step is INameHoldingStep holding)
                        {
                            NameUndoOutcome outcome = holding.HoldNames(order, record.Created, record.Status == OnboardingStepStatus.Applied, undoId);
                            held.AddRange(outcome.Done);
                            if (outcome.Problem == NameUndoProblem.Unknown)
                            {
                                throw Stopped(orderKey, step.Name, outcome.Detail);
                            }
                            if (outcome.Problem != NameUndoProblem.None)
                            {
                                removalStarted = GiveBackOrContinue(stored, order, active, actor, $"Nothing was undone. {step.Name}: {outcome.Detail}.");
                                break;
                            }
                        }
                    }

                    if (!removalStarted)
                    {
                        // (3) Second check, with the names held: a mark or a live source that arrived in between still refuses.
                        Checked second = Check(order, active);
                        if (second.Refusals.Count > 0)
                        {
                            removalStarted = GiveBackOrContinue(stored, order, active, actor, Refused(second).Message);
                        }
                    }

                    notes.AddRange(held.Select(name => $"{name}: held for this customer."));
                }

                // (4) Begin removal in the claim store; from here Unhold is refused there. On a resumed removal this
                // repeats, idempotently, for the names the earlier run didn't reach.
                foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
                {
                    if (step is INameHoldingStep holding)
                    {
                        NameUndoOutcome outcome = holding.BeginUndoRemoval(order, record.Created, undoId);
                        if (outcome.Problem == NameUndoProblem.Unknown)
                        {
                            // Some names may have begun removing, and those can't be given back: only undo goes on.
                            throw StoppedRemoving(orderKey, step.Name, outcome.Detail);
                        }
                        if (outcome.Problem != NameUndoProblem.None)
                        {
                            if (removalStarted || GiveBackOrContinue(stored, order, active, actor, $"Nothing was undone. {step.Name}: {outcome.Detail}."))
                            {
                                throw new OnboardingRefusedException($"The undo of {orderKey} can't begin removing: {step.Name}: {outcome.Detail}. Nothing was removed; check the claims by hand.");
                            }
                        }
                    }
                }

                // ...then the ledger records it before the first removal: from here the run never gives names back.
                stored = stored with { UndoState = OnboardingUndoState.Removing, Actor = actor, UndoId = undoId };
                _ledger.RecordOrder(stored);
            }
            else
            {
                // (4, again) The ledger says removing, but not every name may have begun: apply records Removing as soon
                // as one name refuses to be given back, and an earlier run may have stopped part-way through step 4.
                // Begin removal for every name this undo holds before anything is removed (bam.catalog#7 review round 3).
                // The call is idempotent, and a name another undo holds, or none holds, is left alone.
                foreach (IOnboardingStep step in _steps)
                {
                    OnboardingStepRecord? record = _ledger.Find(orderKey, step.Name);
                    if (record is not null && step is INameHoldingStep holding)
                    {
                        NameUndoOutcome outcome = holding.BeginUndoRemoval(order, record.Created, undoId);
                        if (outcome.Problem == NameUndoProblem.Unknown)
                        {
                            throw StoppedRemoving(orderKey, step.Name, outcome.Detail);
                        }
                        if (outcome.Problem != NameUndoProblem.None)
                        {
                            throw new OnboardingRefusedException($"The undo of {orderKey} can't begin removing: {step.Name}: {outcome.Detail}. Nothing more was removed; check the claims by hand.");
                        }
                    }
                }
            }

            // (5) Remove, last step first.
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
                    if (step is IUndoNotes undoNotes)
                    {
                        notes.AddRange(undoNotes.UndoNotes(order, record.Created));
                    }
                }
                catch (Exception ex)
                {
                    return new OnboardingResult(done, skipped, step.Name, ex.Message) { Notes = notes };
                }
            }

            // (6) Finish the undo for every name this undo holds: the claim store says which, so a name an earlier undo
            // finished, or that a corrected order took back, is left alone, here and on a rerun.
            foreach (IOnboardingStep step in _steps)
            {
                OnboardingStepRecord? record = _ledger.Find(orderKey, step.Name);
                if (record is not null && step is INameHoldingStep holding)
                {
                    NameUndoOutcome outcome = holding.FinishUndo(order, record.Created, undoId);
                    if (outcome.Problem != NameUndoProblem.None)
                    {
                        return new OnboardingResult(done, skipped, step.Name, $"Everything was removed, but the undo couldn't be finished: {outcome.Detail}. Run undo again to finish it.") { Notes = notes };
                    }
                }
            }
            _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.Undone, Actor = actor });
            return new OnboardingResult(done, skipped, null, null) { Notes = FinishNotes(asked, orderKey, order, undoId) };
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
            string? refusal = step is INameHoldingStep holding
                ? holding.CanUndo(order, record.Created, record.Status == OnboardingStepStatus.Applied)
                : step.CanUndo(order, record.Created);
            if (refusal is not null)
            {
                refusals.Add($"{step.Name}: {refusal}");
            }
        }
        LiveCheckSubject subject = new LiveCheckSubject(order.Key, order.OrganizationHandle, active.Select(item => item.Step is IUndoTenant tenant ? tenant.UndoTenant(order, item.Record.Created).TenantId : OnboardingCreated.Tenant(item.Record.Created)).FirstOrDefault(tenant => tenant is not null));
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

    // The notes of an undo that finished, built from every step's record each time it finishes, those an earlier run
    // undid included, so a rerun says them too: the sources asked, every name this undo holds, and what each step
    // leaves for someone else, such as the customer-domain blocks the release step removes (bam.catalog#7 review round 2).
    private List<string> FinishNotes(IReadOnlyList<string> asked, string orderKey, OnboardingOrder order, string? undoId)
    {
        List<string> notes = new List<string>(asked);
        List<(IOnboardingStep Step, OnboardingStepRecord Record)> recorded = _steps
            .Select(step => (Step: step, Record: _ledger.Find(orderKey, step.Name)))
            .Where(item => item.Record is not null)
            .Select(item => (item.Step, item.Record!))
            .ToList();
        if (!string.IsNullOrEmpty(undoId))
        {
            foreach ((IOnboardingStep step, OnboardingStepRecord record) in recorded)
            {
                if (step is INameHoldingStep holding)
                {
                    HeldNamesResult held = holding.HeldNames(record.Created, undoId);
                    notes.AddRange(held.Held.Select(name => $"{name}: held for this customer."));
                    notes.AddRange(held.Unanswered.Select(name => $"{name}: the name claims didn't answer, so whether it's held for this customer couldn't be confirmed."));
                }
            }
        }
        foreach ((IOnboardingStep step, OnboardingStepRecord record) in recorded)
        {
            if (step is IUndoNotes undoNotes)
            {
                notes.AddRange(undoNotes.UndoNotes(order, record.Created));
            }
        }
        return notes.Distinct(StringComparer.Ordinal).ToList();
    }

    private sealed record GiveBack(NameUndoProblem Problem, string? Detail, IReadOnlyList<string> Notes);

    // Unholds every step's names; stops at the first that isn't given back.
    private GiveBack GiveBackAll(OnboardingOrder order, List<(IOnboardingStep Step, OnboardingStepRecord Record)> active)
    {
        List<string> notes = new List<string>();
        foreach ((IOnboardingStep step, OnboardingStepRecord record) in active)
        {
            if (step is INameHoldingStep holding)
            {
                NameUndoOutcome outcome = holding.UnholdNames(order, record.Created);
                if (outcome.Problem != NameUndoProblem.None)
                {
                    return new GiveBack(outcome.Problem, $"{step.Name}: {outcome.Detail}", notes);
                }
                notes.Add($"{step.Name}: names given back.");
            }
        }
        return new GiveBack(NameUndoProblem.None, null, notes);
    }

    // A refused undo gives the names back and throws <paramref name="refusal"/>. If the claim store says removal already
    // began, an earlier run passed both checks and died before the ledger heard: returns true, and the undo carries on.
    private bool GiveBackOrContinue(OnboardingOrderRecord stored, OnboardingOrder order, List<(IOnboardingStep Step, OnboardingStepRecord Record)> active, string actor, string refusal)
    {
        GiveBack giveBack = GiveBackAll(order, active);
        switch (giveBack.Problem)
        {
            case NameUndoProblem.RemovalStarted:
                return true;
            case NameUndoProblem.None:
                _ledger.RecordOrder(stored with { UndoState = OnboardingUndoState.None, Actor = actor, UndoId = null });
                throw new OnboardingRefusedException(refusal + " Every name was given back.");
            default:
                // The ledger stays at holding, so apply or undo finishes giving back.
                throw new OnboardingRefusedException($"{refusal} The names couldn't all be given back ({giveBack.Detail}); run apply or undo again to finish.");
        }
    }

    private static OnboardingRefusedException StoppedRemoving(string orderKey, string step, string? detail) =>
        new OnboardingRefusedException($"The undo of {orderKey} stopped: {step}: {detail}. Nothing was removed; run undo again to carry on.");

    private static OnboardingRefusedException Stopped(string orderKey, string step, string? detail) =>
        new OnboardingRefusedException($"The undo of {orderKey} stopped: {step}: {detail}. Nothing was removed; run undo again to carry on, or apply to give the names back.");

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
        if (stored is not null && stored.UndoState is OnboardingUndoState.Holding or OnboardingUndoState.Removing && stored.ContentHash != order.ContentHash)
        {
            // Only that undo, or an apply of the same order, may touch its names until the undo finishes.
            throw new OnboardingRefusedException(UnfinishedUndoRefusal);
        }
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

    // A step's preview; one that depends on which earlier steps applied is told their names (none for a fresh order).
    private IReadOnlyList<string> Preview(IOnboardingStep step, OnboardingOrder order, bool fresh)
    {
        bool resuming = !fresh && IsResuming(order, step);
        if (step is IAppliedStepsPreview aware)
        {
            HashSet<string> applied = fresh
                ? new HashSet<string>(StringComparer.Ordinal)
                : new HashSet<string>(_steps.Where(other => IsApplied(order, other)).Select(other => other.Name), StringComparer.Ordinal);
            return aware.Preview(order, resuming, applied);
        }
        return step.Preview(order, resuming);
    }

    private bool IsApplied(OnboardingOrder order, IOnboardingStep step) =>
        _ledger.Find(order.Key, step.Name)?.Status == OnboardingStepStatus.Applied;

    private bool IsResuming(OnboardingOrder order, IOnboardingStep step) => IsResuming(_ledger.Find(order.Key, step.Name));

    private static bool IsResuming(OnboardingStepRecord? record) =>
        record is not null && record.Status is OnboardingStepStatus.Started or OnboardingStepStatus.Failed;

    private static IReadOnlyList<string> Merge(IReadOnlyList<string> before, IReadOnlyList<string> created) =>
        before.Concat(created ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();

    // Records a step's Started record, then each item the step is about to make, before it makes it.
    private sealed class StepJournal : IOnboardingJournal
    {
        private readonly IOnboardingLedger _ledger;
        private readonly OnboardingStepRecord _started;
        private readonly List<string> _items;

        public StepJournal(IOnboardingLedger ledger, OnboardingStepRecord started)
        {
            _ledger = ledger;
            _started = started;
            _items = started.Created.ToList();
            _ledger.Record(started);
        }

        public IReadOnlyList<string> Items => _items.ToList();

        public void Intend(params string[] items)
        {
            List<string> added = items.Where(item => !_items.Contains(item, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
            if (added.Count == 0)
            {
                return;
            }
            _items.AddRange(added);
            _ledger.Record(_started with { Created = _items.ToList() });
        }
    }
}
