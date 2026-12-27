using Bam.Protocol.Claims;
namespace Bam.Catalog.Onboarding;

/// <summary>The prefixes steps use for what they record as created, and reading them back.</summary>
internal static class OnboardingCreated
{
    /// <summary>The tenant id a step worked under.</summary>
    public const string TenantPrefix = "tenant:";

    /// <summary>A name a step claimed (or adopted, or reclaimed).</summary>
    public const string ClaimPrefix = "claim:";

    /// <summary>The tenant id recorded in <paramref name="created"/>, or null.</summary>
    public static string? Tenant(IEnumerable<string> created) =>
        Values(created, TenantPrefix).FirstOrDefault();

    /// <summary>The values recorded with one prefix.</summary>
    public static IEnumerable<string> Values(IEnumerable<string> created, string prefix) =>
        (created ?? Array.Empty<string>()).Where(item => item.StartsWith(prefix, StringComparison.Ordinal)).Select(item => item.Substring(prefix.Length));
}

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
/// the undo is refused. Kept off <see cref="IOnboardingStep"/>, whose members the design fixes.
/// </summary>
internal interface INameHoldingStep
{
    /// <summary>Holds every name the step claimed, for the same tenant and order, recording <paramref name="undoId"/>.</summary>
    NameUndoOutcome HoldNames(OnboardingOrder order, IReadOnlyList<string> created, string undoId);

    /// <summary>Says removal began for every held name: from here Unhold is refused.</summary>
    NameUndoOutcome BeginUndoRemoval(OnboardingOrder order, IReadOnlyList<string> created, string undoId);

    /// <summary>Says the undo finished for every held name: from here a corrected order may reclaim them.</summary>
    NameUndoOutcome FinishUndo(OnboardingOrder order, IReadOnlyList<string> created, string undoId);

    /// <summary>Gives every held name back to the same tenant and order, keeping its marks. Idempotent.</summary>
    NameUndoOutcome UnholdNames(OnboardingOrder order, IReadOnlyList<string> created);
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
            if (!string.IsNullOrWhiteSpace(order.Corrects) && claim.OrderKey == order.Corrects)
            {
                return new ClaimPlan(name, ClaimPlanKind.Reclaim, claim);
            }
            if (claim.OrderKey == order.Key)
            {
                throw new OnboardingRefusedException($"{name} is held for this customer since {Since(claim)}. Apply with --corrects {order.Key} to take it back with a new tenant id.");
            }
            throw new OnboardingRefusedException($"{name} is held for another customer.");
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
            ClaimPlanKind.Reclaim => Run(() => claims.ReclaimAsync(plan.Name, order.Corrects!, tenantId, order.Key)),
            _ => Run(() => claims.ClaimAsync(plan.Name, kind, tenantId, order.Key)),
        };
        return result is NameClaimResult.Refused refused ? $"{plan.Name} couldn't be claimed: {Reason(refused.Reason)}." : null;
    }

    /// <summary>Whether undo may run for these names: each still this tenant's and order's, with no mark but published.</summary>
    public static string? CanUndo(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created)
    {
        string? tenantId = OnboardingCreated.Tenant(created);
        List<string> reasons = new List<string>();
        foreach (string name in OnboardingCreated.Values(created, OnboardingCreated.ClaimPrefix))
        {
            NameOwnerResult owner;
            try
            {
                owner = Repeat(() => claims.OwnerAsync(name), result => result is NameOwnerResult.Refused { Reason: NameClaimRefusal.Unreachable });
            }
            catch (Exception)
            {
                reasons.Add($"the name claims didn't answer for {name}");
                continue;
            }
            if (owner is NameOwnerResult.Refused)
            {
                reasons.Add($"the name claims didn't answer for {name}");
                continue;
            }
            NameClaim? claim = owner is NameOwnerResult.Found found ? found.Claim : null;
            if (claim is null)
            {
                reasons.Add($"it can't confirm it made {name}: there is no claim");
            }
            else if (claim.TenantId != tenantId || claim.OrderKey != order.Key)
            {
                reasons.Add($"it can't confirm it made {name}: the claim belongs to another order");
            }
            else if (claim.Marks.Any(mark => mark.Mark != NameMark.Published))
            {
                reasons.Add($"{name} carries a live mark ({string.Join(", ", claim.Marks.Where(mark => mark.Mark != NameMark.Published).Select(mark => mark.Mark.ToString().ToLowerInvariant()).Distinct())})");
            }
        }
        return reasons.Count == 0 ? null : string.Join("; ", reasons);
    }

    /// <summary>Holds every name in <paramref name="created"/> for its tenant and this order, recording the undo.</summary>
    public static NameUndoOutcome Hold(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created, string undoId)
    {
        string tenantId = OnboardingCreated.Tenant(created) ?? string.Empty;
        return EachName(created, "held", name => claims.HoldAsync(name, tenantId, order.Key, undoId));
    }

    /// <summary>Says removal began for every name in <paramref name="created"/>.</summary>
    public static NameUndoOutcome BeginUndoRemoval(INameClaims claims, IReadOnlyList<string> created, string undoId) =>
        EachName(created, "marked as removing", name => claims.BeginUndoRemovalAsync(name, undoId));

    /// <summary>Says the undo finished for every name in <paramref name="created"/>.</summary>
    public static NameUndoOutcome FinishUndo(INameClaims claims, IReadOnlyList<string> created, string undoId) =>
        EachName(created, "marked as undone", name => claims.FinishUndoAsync(name, undoId));

    /// <summary>Gives every name in <paramref name="created"/> back to its tenant and this order.</summary>
    public static NameUndoOutcome Unhold(INameClaims claims, OnboardingOrder order, IReadOnlyList<string> created)
    {
        string tenantId = OnboardingCreated.Tenant(created) ?? string.Empty;
        return EachName(created, "given back", name => claims.UnholdAsync(name, tenantId, order.Key));
    }

    /// <summary>The claim this order holds on a name, or null (also when the store didn't say).</summary>
    public static NameClaim? OwnedByOrder(INameClaims claims, string name, OnboardingOrder order)
    {
        NameOwnerResult owner = Run(() => claims.OwnerAsync(name));
        return owner is NameOwnerResult.Found { Claim: NameClaim claim } && claim.State == NameClaimState.Claimed && claim.OrderKey == order.Key ? claim : null;
    }

    /// <summary>How many times a call the claim store didn't answer is made in all before the run stops and reports.</summary>
    public const int Attempts = 3;

    // One call per claimed name; Unreachable repeats the same call (every write is idempotent), and is never read as a refusal.
    private static NameUndoOutcome EachName(IReadOnlyList<string> created, string verb, Func<string, Task<NameClaimResult>> call)
    {
        List<string> done = new List<string>();
        foreach (string name in OnboardingCreated.Values(created, OnboardingCreated.ClaimPrefix))
        {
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

    /// <summary>A new opaque tenant id, never derived from the name.</summary>
    public static string NewTenantId() => Guid.NewGuid().ToString("N");

    // "Held since" is when the undo held the name: Begin and Finish change the row afterwards, so UpdatedUtc isn't it (bam.protocol#361 round 2).
    private static string Since(NameClaim claim) => (claim.Undo?.HeldUtc ?? claim.UpdatedUtc).ToString("yyyy-MM-dd HH:mm") + " UTC";

    // The steps are synchronous; the claim store's contract is async (bam.protocol#356).
    private static T Run<T>(Func<Task<T>> call) => call().GetAwaiter().GetResult();
}
