using Bam.Protocol.Claims;
namespace Bam.Catalog.Onboarding;

/// <summary>The prefixes steps use for what they record as created, and reading them back.</summary>
internal static class OnboardingCreated
{
    /// <summary>The tenant id a step worked under.</summary>
    public const string TenantPrefix = "tenant:";

    /// <summary>A name a step claimed (or adopted, or reclaimed).</summary>
    public const string ClaimPrefix = "claim:";

    /// <summary>The last tenant id recorded in <paramref name="created"/>, or null. Undo doesn't trust it alone: a step
    /// may record two, and the claim says which one it worked under (<see cref="NameClaimSteps.UndoTenant"/>).</summary>
    public static string? Tenant(IEnumerable<string> created) =>
        Values(created, TenantPrefix).LastOrDefault();

    /// <summary>The values recorded with one prefix.</summary>
    public static IEnumerable<string> Values(IEnumerable<string> created, string prefix) =>
        (created ?? Array.Empty<string>()).Where(item => item.StartsWith(prefix, StringComparison.Ordinal)).Select(item => item.Substring(prefix.Length));
}

/// <summary>The tenant id an undo works under, or why it can't tell.</summary>
/// <param name="TenantId">The id, or null when the step recorded none (or <paramref name="Refusal"/> is set).</param>
/// <param name="Refusal">Why undo may not run, or null.</param>
internal sealed record UndoTenantChoice(string? TenantId, string? Refusal);

/// <summary>
/// A step whose undo works under the tenant id the claim on the organization's handle holds (bam.catalog#7 review round
/// 2): a step's record can list two ids when a claim reported as unanswered landed later, and only the claim says which
/// one the order holds. Kept off <see cref="IOnboardingStep"/>, whose members the design fixes.
/// </summary>
internal interface IUndoTenant
{
    /// <summary>The tenant id the undo of <paramref name="created"/> works under, as <see cref="NameClaimSteps.UndoTenant"/>.</summary>
    UndoTenantChoice UndoTenant(OnboardingOrder order, IReadOnlyList<string> created);
}

/// <summary>
/// A step whose preview depends on which earlier steps of the order applied (bam.catalog#7 review round 3). Kept off
/// <see cref="IOnboardingStep"/>, whose members the design fixes; the run calls it in place of
/// <see cref="IOnboardingStep.Preview"/> when a step has it.
/// </summary>
internal interface IAppliedStepsPreview
{
    /// <summary>Previews as <see cref="IOnboardingStep.Preview"/>, knowing the names of the steps already applied.</summary>
    IReadOnlyList<string> Preview(OnboardingOrder order, bool resuming, IReadOnlySet<string> applied);
}

/// <summary>Which of a step's names an undo holds, as the claim store says.</summary>
/// <param name="Held">The names it shows as held by the undo.</param>
/// <param name="Unanswered">The names it didn't answer for, even after repeating the read.</param>
internal sealed record HeldNamesResult(IReadOnlyList<string> Held, IReadOnlyList<string> Unanswered);

/// <summary>How one undo call over a step's names ended.</summary>
internal enum NameUndoProblem
{
    /// <summary>Every name applied.</summary>
    None,

    /// <summary>The claim store refused a name.</summary>
    Refused,

    /// <summary>The claim store didn't answer, even after repeating the call: the outcome is unknown, not a failure.</summary>
    Unknown,

    /// <summary>Unhold was refused because the name's undo already began removing.</summary>
    RemovalStarted,
}

/// <summary>What one undo call over a step's names did.</summary>
/// <param name="Done">The names it applied to.</param>
/// <param name="Problem">How it ended.</param>
/// <param name="Detail">The problem in words, or null.</param>
internal sealed record NameUndoOutcome(IReadOnlyList<string> Done, NameUndoProblem Problem, string? Detail);

/// <summary>
/// A step whose names undo holds before it removes anything (threeheadz-tracker#94, revision 13, Changing and removing
/// customers): hold, then begin removal, then finish, each carrying the undo's id, or give back with <c>Unhold</c> when
/// the undo is refused. Kept off <see cref="IOnboardingStep"/>, whose members the design fixes. Every call reads the
/// claim store first and acts only on names it shows as this order's, so a name a stopped step never claimed is left
/// alone, and a name an earlier undo holds is never finished by this one.
/// </summary>
internal interface INameHoldingStep
{
    /// <summary>
    /// Whether undo may run, as <see cref="IOnboardingStep.CanUndo"/>. <paramref name="confirmed"/> is false when the
    /// step's record isn't <see cref="OnboardingStepStatus.Applied"/>: it may name a claim the step meant to make and
    /// never did, so a name the claim store shows as no claim, or as another order's, is left alone instead of refused.
    /// </summary>
    string? CanUndo(OnboardingOrder order, IReadOnlyList<string> created, bool confirmed);

    /// <summary>Holds every name the step claimed that the claim store shows as this tenant's and order's, recording <paramref name="undoId"/>.</summary>
    NameUndoOutcome HoldNames(OnboardingOrder order, IReadOnlyList<string> created, bool confirmed, string undoId);

    /// <summary>Says removal began for every name this undo holds: from here Unhold is refused.</summary>
    NameUndoOutcome BeginUndoRemoval(OnboardingOrder order, IReadOnlyList<string> created, string undoId);

    /// <summary>Says the undo finished for every name this undo holds, and no other: from here a corrected order may reclaim them.</summary>
    NameUndoOutcome FinishUndo(OnboardingOrder order, IReadOnlyList<string> created, string undoId);

    /// <summary>Gives every name held for this tenant and order back, keeping its marks. Idempotent.</summary>
    NameUndoOutcome UnholdNames(OnboardingOrder order, IReadOnlyList<string> created);

    /// <summary>The names in <paramref name="created"/> the claim store shows as held by <paramref name="undoId"/>, and those it didn't answer for.</summary>
    HeldNamesResult HeldNames(IReadOnlyList<string> created, string undoId);
}

/// <summary>
/// A step that records, in the ledger, what it's about to make before it makes it, so a run that stops part-way still
/// leaves undo a record of everything that may exist (bam.catalog#7 review). Kept off <see cref="IOnboardingStep"/>,
/// whose members the design fixes.
/// </summary>
internal interface IJournaledStep
{
    /// <summary>Applies the order as <see cref="IOnboardingStep.Apply"/>, telling <paramref name="journal"/> each item before writing it.</summary>
    IReadOnlyList<string> Apply(OnboardingOrder order, bool resuming, IOnboardingJournal journal);
}

/// <summary>Where a step records what it's about to make. Each call is stored before it returns, and throws if the store refuses.</summary>
internal interface IOnboardingJournal
{
    /// <summary>Records that the step is about to make <paramref name="items"/>.</summary>
    void Intend(params string[] items);
}

/// <summary>A journal that records nothing, for a step applied outside a run.</summary>
internal sealed class NoJournal : IOnboardingJournal
{
    public static NoJournal Instance { get; } = new NoJournal();

    public void Intend(params string[] items)
    {
    }
}

/// <summary>A step with something to say after its undo, such as work left for release-ops.</summary>
internal interface IUndoNotes
{
    /// <summary>What the undo of <paramref name="created"/> leaves for someone else to do.</summary>
    IReadOnlyList<string> UndoNotes(OnboardingOrder order, IReadOnlyList<string> created);
}

/// <summary>How a step will come to own a name.</summary>
internal enum ClaimPlanKind
{
    /// <summary>Claim it with a new tenant id.</summary>
    New,

    /// <summary>This order already claimed it (a resume): use its tenant id.</summary>
    Adopt,

    /// <summary>It's held for the order this one corrects: take it back with a new tenant id.</summary>
    Reclaim,
}

/// <summary>How a step will come to own a name, and the claim it found.</summary>
internal sealed record ClaimPlan(string Name, ClaimPlanKind Kind, NameClaim? Current);

/// <summary>
/// The claim-first rules the organization and brand steps share (threeheadz-tracker#94, revision 13, Name claims).
/// The claim row is the only proof of ownership: resume adopts only a claim naming this order, and a held name is
/// taken back only by the order that corrects the one it's held for.
/// </summary>
internal static class NameClaimSteps
{
    /// <summary>Plans how <paramref name="order"/> comes to own <paramref name="name"/>, refusing when it can't.</summary>
    public static ClaimPlan Plan(INameClaims claims, string name, OnboardingOrder order, string takenMessage)
    {
        NameOwnerResult owner = Run(() => claims.OwnerAsync(name));
        if (owner is NameOwnerResult.Refused refusedOwner)
        {
            throw new OnboardingRefusedException($"The name claims couldn't say who owns {name} ({Reason(refusedOwner.Reason)}); nothing was written. Try again.");
        }
        // No claim doesn't mean the name is free: the claim itself is the one conditional write that decides.
        NameClaim? claim = owner is NameOwnerResult.Found found ? found.Claim : null;
        if (claim is null || claim.State == NameClaimState.Released)
        {
            return new ClaimPlan(name, ClaimPlanKind.New, claim);
        }
        if (claim.State == NameClaimState.Claimed && claim.OrderKey == order.Key)
        {
            return new ClaimPlan(name, ClaimPlanKind.Adopt, claim);
        }
        if (claim.State == NameClaimState.Held)
        {
            // A corrected order takes back names held for the order it corrects and for its own key: an earlier
            // correction under this key may have been undone before it took back every name (bam.catalog#7 review round 2).
            bool correcting = !string.IsNullOrWhiteSpace(order.Corrects) && (claim.OrderKey == order.Corrects || claim.OrderKey == order.Key);
            if ((correcting || claim.OrderKey == order.Key) && claim.Undo?.Stage != NameUndoStage.Finished)
            {
                // Only that undo, or an apply of the same order, may touch the name until the undo finishes.
                throw new OnboardingRefusedException($"{name} is held for {claim.OrderKey} by an undo that hasn't finished. Finish the undo first: run undo {claim.OrderKey} again.");
            }
            if (correcting)
            {
                return new ClaimPlan(name, ClaimPlanKind.Reclaim, claim);
            }
            if (claim.OrderKey == order.Key)
            {
                throw new OnboardingRefusedException($"{name} is held for this customer since {Since(claim)}. Apply with --corrects {order.Key} to take it back with a new tenant id.");
            }
            throw new OnboardingRefusedException($"{name} is held for another customer ({claim.OrderKey}).");
        }
        if (claim.State == NameClaimState.Retired)
        {
            throw new OnboardingRefusedException($"The name {name} is retired.");
        }
        throw new OnboardingRefusedException(takenMessage);
    }

    /// <summary>The plan's line for a name.</summary>
    public static string Describe(ClaimPlan plan, string newLine) => plan.Kind switch
    {
        ClaimPlanKind.Adopt => $"Adopt the claim on {plan.Name} this order already made (tenant {plan.Current!.TenantId}).",
        ClaimPlanKind.Reclaim => $"Take back {plan.Name}, held for {plan.Current!.OrderKey} since {Since(plan.Current)}, with this order's new tenant id.",
        _ => newLine,
    };

    /// <summary>Carries a plan out: claims, adopts or reclaims the name for <paramref name="tenantId"/>.</summary>
    /// <returns>Null when it applied, otherwise why not.</returns>
    public static string? Apply(INameClaims claims, ClaimPlan plan, NameKind kind, string tenantId, OnboardingOrder order)
    {
        NameClaimResult result = plan.Kind switch
        {
            ClaimPlanKind.Adopt => plan.Current!.TenantId == tenantId
                ? (NameClaimResult)new NameClaimResult.Applied(plan.Current)
                : new NameClaimResult.Refused(NameClaimRefusal.NotOwner, plan.Current),
            ClaimPlanKind.Reclaim => Run(() => claims.ReclaimAsync(plan.Name, plan.Current!.OrderKey, tenantId, order.Key)),
            _ => Run(() => claims.ClaimAsync(plan.Name, kind, tenantId, order.Key)),
        };
        return result is NameClaimResult.Refused refused ? $"{plan.Name} couldn't be claimed: {Reason(refused.Reason)}." : null;
    }

    /// <summary>
    /// Whether undo may run for these names: each still this tenant's and order's, with no mark but published. When the
    /// record isn't <paramref name="confirmed"/>, a name the claim store shows as no claim or as someone else's was
    /// never made by this order and is left alone. A claim store that doesn't answer refuses.
    /// </summary>
    public static string? CanUndo(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created, bool confirmed)
    {
        UndoTenantChoice tenant = UndoTenant(claims, order, created);
        if (tenant.Refusal is not null)
        {
            return tenant.Refusal;
        }
        string? tenantId = tenant.TenantId;
        List<string> reasons = new List<string>();
        foreach (string name in OnboardingCreated.Values(created, OnboardingCreated.ClaimPrefix))
        {
            NameClaim? claim;
            if (!TryRead(claims, name, out claim))
            {
                reasons.Add($"the name claims didn't answer for {name}");
                continue;
            }
            if (!IsOrders(claim, tenantId, order))
            {
                if (confirmed)
                {
                    reasons.Add(claim is null
                        ? $"it can't confirm it made {name}: there is no claim"
                        : claim.TenantId != tenantId || claim.OrderKey != order.Key
                            ? $"it can't confirm it made {name}: the claim belongs to another order"
                            : $"it can't confirm it made {name}: the claim is {claim.State.ToString().ToLowerInvariant()}");
                }
                continue;
            }
            if (claim!.Marks.Any(mark => mark.Mark != NameMark.Published))
            {
                reasons.Add($"{name} carries a live mark ({string.Join(", ", claim.Marks.Where(mark => mark.Mark != NameMark.Published).Select(mark => mark.Mark.ToString().ToLowerInvariant()).Distinct())})");
            }
        }
        return reasons.Count == 0 ? null : string.Join("; ", reasons);
    }

    /// <summary>Holds every name in <paramref name="created"/> the claim store shows as its tenant's and this order's (every name, when <paramref name="confirmed"/>), recording the undo.</summary>
    public static NameUndoOutcome Hold(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created, bool confirmed, string undoId)
    {
        UndoTenantChoice tenant = UndoTenant(claims, order, created);
        if (tenant.Refusal is not null)
        {
            return new NameUndoOutcome(Array.Empty<string>(), NameUndoProblem.Refused, tenant.Refusal);
        }
        string tenantId = tenant.TenantId ?? string.Empty;
        return EachName(claims, created, claim => confirmed || IsOrders(claim, tenantId, order), "held", name => claims.HoldAsync(name, tenantId, order.Key, undoId));
    }

    /// <summary>Says removal began for every name in <paramref name="created"/> that this undo holds.</summary>
    public static NameUndoOutcome BeginUndoRemoval(INameClaims claims, IReadOnlyList<string> created, string undoId) =>
        EachName(claims, created, claim => HeldBy(claim, undoId), "marked as removing", name => claims.BeginUndoRemovalAsync(name, undoId));

    /// <summary>Says the undo finished for every name in <paramref name="created"/> that this undo holds, and no other.</summary>
    public static NameUndoOutcome FinishUndo(INameClaims claims, IReadOnlyList<string> created, string undoId) =>
        EachName(claims, created, claim => HeldBy(claim, undoId), "marked as undone", name => claims.FinishUndoAsync(name, undoId));

    /// <summary>Gives every name in <paramref name="created"/> that is its tenant's and this order's back.</summary>
    public static NameUndoOutcome Unhold(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created)
    {
        UndoTenantChoice tenant = UndoTenant(claims, order, created);
        if (tenant.Refusal is not null)
        {
            return new NameUndoOutcome(Array.Empty<string>(), NameUndoProblem.Refused, tenant.Refusal);
        }
        string tenantId = tenant.TenantId ?? string.Empty;
        return EachName(claims, created, claim => IsOrders(claim, tenantId, order), "given back", name => claims.UnholdAsync(name, tenantId, order.Key));
    }

    /// <summary>The names in <paramref name="created"/> the claim store shows as held by <paramref name="undoId"/>, and those it didn't answer for.</summary>
    public static HeldNamesResult HeldNames(INameClaims claims, IReadOnlyList<string> created, string undoId)
    {
        List<string> held = new List<string>();
        List<string> unanswered = new List<string>();
        foreach (string name in OnboardingCreated.Values(created, OnboardingCreated.ClaimPrefix).Distinct(StringComparer.Ordinal))
        {
            if (!TryRead(claims, name, out NameClaim? claim))
            {
                unanswered.Add(name);
            }
            else if (HeldBy(claim, undoId))
            {
                held.Add(name);
            }
        }
        return new HeldNamesResult(held, unanswered);
    }

    /// <summary>
    /// The tenant id an undo of <paramref name="created"/> works under, for its checks, holds, the occupancy read, the
    /// live checks and its removals. A step's record can list two ids: a claim the store reported as unanswered may have
    /// landed after the next attempt chose a new id, and that attempt then adopted the first. So the claim on the
    /// organization's handle decides: when it names this order with an id the step recorded, that id; when it names this
    /// order with one the step didn't record, undo is refused. A claim held for this key by an undo that finished
    /// belongs to the order this one corrects, and doesn't count. With no claim of this order, nothing the step claimed
    /// is there, and the last id it recorded is used. A claim store that doesn't answer refuses when the step recorded
    /// more than one id.
    /// </summary>
    public static UndoTenantChoice UndoTenant(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created)
    {
        List<string> recorded = OnboardingCreated.Values(created, OnboardingCreated.TenantPrefix).Distinct(StringComparer.Ordinal).ToList();
        if (recorded.Count == 0)
        {
            return new UndoTenantChoice(null, null);
        }
        if (!TryRead(claims, order.OrganizationHandle, out NameClaim? claim))
        {
            return recorded.Count == 1
                ? new UndoTenantChoice(recorded[0], null)
                : new UndoTenantChoice(null, $"the name claims didn't answer for {order.OrganizationHandle}, so which tenant id this order holds is unknown");
        }
        if (claim is not null && claim.OrderKey == order.Key && claim.State is NameClaimState.Claimed or NameClaimState.Held)
        {
            if (recorded.Contains(claim.TenantId, StringComparer.Ordinal))
            {
                return new UndoTenantChoice(claim.TenantId, null);
            }
            if (!(claim.State == NameClaimState.Held && claim.Undo?.Stage == NameUndoStage.Finished))
            {
                return new UndoTenantChoice(null, $"the claim on {order.OrganizationHandle} names this order with a tenant id it never recorded, so nothing proves what it made; check it by hand");
            }
        }
        return new UndoTenantChoice(recorded[^1], null);
    }

    /// <summary>The claim this order holds on a name, or null (also when the store didn't say).</summary>
    public static NameClaim? OwnedByOrder(INameClaims claims, string name, OnboardingOrder order) => OwnedByOrder(claims, name, order, out bool _);

    /// <summary>The claim this order holds on a name, or null; <paramref name="answered"/> is false when the claim store didn't answer, even after repeating the read.</summary>
    public static NameClaim? OwnedByOrder(INameClaims claims, string name, OnboardingOrder order, out bool answered)
    {
        answered = TryRead(claims, name, out NameClaim? claim);
        return answered && claim is not null && claim.State == NameClaimState.Claimed && claim.OrderKey == order.Key ? claim : null;
    }

    /// <summary>How many times a call the claim store didn't answer is made in all before the run stops and reports.</summary>
    public const int Attempts = 3;

    // One call per claimed name the claim store shows as selected; Unreachable repeats the same call (every write is
    // idempotent), and is never read as a refusal. When the read itself isn't answered, the call is made anyway: each
    // is conditional, so the store refuses a name that isn't the caller's, and an unanswered call reports unknown.
    private static NameUndoOutcome EachName(INameClaims claims, IReadOnlyList<string> created, Func<NameClaim?, bool> selected, string verb, Func<string, Task<NameClaimResult>> call)
    {
        List<string> done = new List<string>();
        foreach (string name in OnboardingCreated.Values(created, OnboardingCreated.ClaimPrefix))
        {
            if (TryRead(claims, name, out NameClaim? current) && !selected(current))
            {
                continue;
            }
            NameClaimResult result = Repeat(() => call(name), answer => answer is NameClaimResult.Refused { Reason: NameClaimRefusal.Unreachable });
            if (result is NameClaimResult.Refused refused)
            {
                return refused.Reason switch
                {
                    NameClaimRefusal.Unreachable => new NameUndoOutcome(done, NameUndoProblem.Unknown, $"the name claims didn't answer for {name}, so whether it was {verb} is unknown"),
                    NameClaimRefusal.UndoRemovalStarted => new NameUndoOutcome(done, NameUndoProblem.RemovalStarted, $"{name}'s undo already began removing"),
                    _ => new NameUndoOutcome(done, NameUndoProblem.Refused, $"{name} couldn't be {verb}: {Reason(refused.Reason)}"),
                };
            }
            done.Add(name);
        }
        return new NameUndoOutcome(done, NameUndoProblem.None, null);
    }

    // Reads a name's claim, repeating an unanswered read; false when there is no answer.
    private static bool TryRead(INameClaims claims, string name, out NameClaim? claim)
    {
        claim = null;
        NameOwnerResult owner;
        try
        {
            owner = Repeat(() => claims.OwnerAsync(name), result => result is NameOwnerResult.Refused { Reason: NameClaimRefusal.Unreachable });
        }
        catch (Exception)
        {
            return false;
        }
        if (owner is NameOwnerResult.Refused)
        {
            return false;
        }
        claim = owner is NameOwnerResult.Found found ? found.Claim : null;
        return true;
    }

    // The claim is this tenant's and order's, claimed or held.
    private static bool IsOrders(NameClaim? claim, string? tenantId, OnboardingOrder order) =>
        claim is not null && claim.State is NameClaimState.Claimed or NameClaimState.Held && claim.TenantId == tenantId && claim.OrderKey == order.Key;

    // The claim is held by this undo.
    private static bool HeldBy(NameClaim? claim, string undoId) =>
        claim is not null && claim.State == NameClaimState.Held && claim.Undo?.UndoId == undoId;

    private static T Repeat<T>(Func<Task<T>> call, Func<T, bool> unanswered)
    {
        T result = Run(call);
        for (int attempt = 1; attempt < Attempts && unanswered(result); attempt++)
        {
            result = Run(call);
        }
        return result;
    }

    /// <summary>A refusal in words.</summary>
    public static string Reason(NameClaimRefusal reason) => reason switch
    {
        NameClaimRefusal.InvalidName => "it isn't a lower-case host label",
        NameClaimRefusal.Reserved => "it's reserved",
        NameClaimRefusal.Retired => "it's retired",
        NameClaimRefusal.HeldByOrganization => "an existing organization holds it",
        NameClaimRefusal.AlreadyClaimed => "it's already claimed",
        NameClaimRefusal.Held => "it's held for a customer",
        NameClaimRefusal.NotHeld => "it isn't held",
        NameClaimRefusal.NotOwner => "it belongs to another tenant",
        NameClaimRefusal.WrongOrder => "it belongs to another order",
        NameClaimRefusal.WrongUndo => "another undo holds it",
        NameClaimRefusal.HasMarks => "it carries a live mark",
        NameClaimRefusal.UndoUnfinished => "an undo is unfinished",
        NameClaimRefusal.CallerNotAllowed => "this service may not change it",
        NameClaimRefusal.MarkNotAllowed => "this service may not mark it",
        NameClaimRefusal.Unreachable => "the claim store didn't answer",
        NameClaimRefusal.NotClaimed => "there is no claim on it",
        NameClaimRefusal.InvalidTenantId => "the tenant id isn't valid",
        NameClaimRefusal.AcceptanceNotRefused => "its acceptance wasn't refused",
        NameClaimRefusal.UndoRemovalStarted => "its undo already began removing",
        NameClaimRefusal.UndoRemovalNotStarted => "its undo hasn't begun removing",
        _ => reason.ToString(),
    };

    // "Held since" is when the undo held the name: Begin and Finish change the row afterwards, so UpdatedUtc isn't it (bam.protocol#361 round 2).
    private static string Since(NameClaim claim) => (claim.Undo?.HeldUtc ?? claim.UpdatedUtc).ToString("yyyy-MM-dd HH:mm") + " UTC";

    // The steps are synchronous; the claim store's contract is async (bam.protocol#356).
    private static T Run<T>(Func<Task<T>> call) => call().GetAwaiter().GetResult();
}
