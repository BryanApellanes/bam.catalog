// bam.protocol#356 (interface PR bam.protocol#361 pending) replaces this file. Every type here is a namespace-local copy of the pinned
// contract, with the same names and shapes, so the swap is a reference change. Nothing here implements the claim store:
// the one claim store belongs to the identity service (threeheadz-tracker#94, revision 13, Name claims).

namespace Bam.Catalog.Onboarding;

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>What a claimed name names.</summary>
internal enum NameKind
{
    /// <summary>An organization's handle.</summary>
    Organization,

    /// <summary>A brand's handle.</summary>
    Brand,
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>Where a claim stands.</summary>
internal enum NameClaimState
{
    /// <summary>Owned by one tenant for one order.</summary>
    Claimed,

    /// <summary>Held for the same customer by an undo, until a corrected order reclaims it.</summary>
    Held,

    /// <summary>Released to everyone; only a name with no marks gets here.</summary>
    Released,

    /// <summary>Retired: nobody gets it again.</summary>
    Retired,
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>A live event that someone relied on the name.</summary>
internal enum NameMark
{
    /// <summary>A certificate for a host carrying it was approved.</summary>
    Published,

    /// <summary>The organization was charged.</summary>
    Billed,

    /// <summary>An invitation was accepted.</summary>
    Member,
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>One mark on a claim.</summary>
/// <param name="Mark">The mark.</param>
/// <param name="MarkedBy">The service that wrote it.</param>
/// <param name="AcceptanceId">For a <see cref="NameMark.Member"/> mark, the acceptance that wrote it.</param>
/// <param name="MarkedUtc">When.</param>
internal sealed record NameMarkEntry(NameMark Mark, string MarkedBy, string? AcceptanceId, DateTime MarkedUtc);

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>One claimed name: the only proof of who owns it.</summary>
/// <param name="Name">The lower-case name.</param>
/// <param name="Kind">Organization or brand.</param>
/// <param name="TenantId">The owning tenant.</param>
/// <param name="OrderKey">The order that claimed it.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Marks">Its live marks.</param>
/// <param name="Undo">The undo holding the name, if any; Reclaim and Unhold clear it.</param>
/// <param name="UpdatedUtc">When it last changed (when it was held, for a held claim).</param>
internal sealed record NameClaim(string Name, NameKind Kind, string TenantId, string OrderKey, NameClaimState State, IReadOnlyList<NameMarkEntry> Marks, NameClaimUndo? Undo, DateTime UpdatedUtc);

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>How far the undo holding a name has gone.</summary>
internal enum NameUndoStage
{
    /// <summary>Held for the undo; Unhold still gives it back.</summary>
    Holding,

    /// <summary>The undo began removing; Unhold is refused.</summary>
    Removing,

    /// <summary>The undo finished; the name stays held, and Reclaim and Release are allowed.</summary>
    Finished,
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>The undo holding a name.</summary>
/// <param name="UndoId">The ledger's undo record id.</param>
/// <param name="Stage">How far it has gone.</param>
/// <param name="HeldUtc">When the undo held the name; repeats of the hold leave it alone, and Begin and Finish don't change it.</param>
internal sealed record NameClaimUndo(string UndoId, NameUndoStage Stage, DateTime HeldUtc);

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>Why a claim store refused a change.</summary>
internal enum NameClaimRefusal
{
    /// <summary>The name isn't a lower-case host label.</summary>
    InvalidName,

    /// <summary>The name is one of ours, or kept for another order.</summary>
    Reserved,

    /// <summary>The name is retired.</summary>
    Retired,

    /// <summary>An organization registered before claims existed holds it.</summary>
    HeldByOrganization,

    /// <summary>Someone already claimed it.</summary>
    AlreadyClaimed,

    /// <summary>It's held for a customer.</summary>
    Held,

    /// <summary>The change needs it held, and it isn't.</summary>
    NotHeld,

    /// <summary>There is no claim on the name.</summary>
    NotClaimed,

    /// <summary>It belongs to another tenant.</summary>
    NotOwner,

    /// <summary>It belongs to another order.</summary>
    WrongOrder,

    /// <summary>The name is held by a different undo.</summary>
    WrongUndo,

    /// <summary>The tenant id isn't a valid one.</summary>
    InvalidTenantId,

    /// <summary>It carries marks that forbid the change.</summary>
    HasMarks,

    /// <summary>An undo of its order is unfinished.</summary>
    UndoUnfinished,

    /// <summary>The undo holding the name has started removing, so the name can't be given back.</summary>
    UndoRemovalStarted,

    /// <summary>The undo holding the name hasn't begun removing, so it can't finish.</summary>
    UndoRemovalNotStarted,

    /// <summary>The member mark's acceptance wasn't refused, so its mark stays.</summary>
    AcceptanceNotRefused,

    /// <summary>The calling service may not make this change.</summary>
    CallerNotAllowed,

    /// <summary>The calling service may not write this mark.</summary>
    MarkNotAllowed,

    /// <summary>The claim store didn't answer, so the outcome is unknown: repeat the same call, or stop and report. Never assume it failed.</summary>
    Unreachable,
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>Whether a claim change applied: every change is one conditional write whose result says so.</summary>
internal abstract record NameClaimResult
{
    private NameClaimResult()
    {
    }

    /// <summary>Whether the change applied.</summary>
    public abstract bool IsApplied { get; }

    /// <summary>The change applied.</summary>
    /// <param name="Claim">The claim as it now stands.</param>
    internal sealed record Applied(NameClaim Claim) : NameClaimResult
    {
        /// <inheritdoc />
        public override bool IsApplied => true;
    }

    /// <summary>The change was refused and nothing changed.</summary>
    /// <param name="Reason">Why.</param>
    /// <param name="Current">The claim as it stands, when there is one and the caller may see it.</param>
    internal sealed record Refused(NameClaimRefusal Reason, NameClaim? Current) : NameClaimResult
    {
        /// <inheritdoc />
        public override bool IsApplied => false;
    }
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>Who owns a name. Never null: <see cref="NoClaim"/> says there is no claim, which doesn't mean the name is free.</summary>
internal abstract record NameOwnerResult
{
    private NameOwnerResult()
    {
    }

    /// <summary>The name has a claim.</summary>
    /// <param name="Claim">The claim.</param>
    internal sealed record Found(NameClaim Claim) : NameOwnerResult;

    /// <summary>There is no claim. The name may still be reserved, retired or held by an organization.</summary>
    internal sealed record NoClaim : NameOwnerResult;

    /// <summary>The store didn't say.</summary>
    /// <param name="Reason">Why (<see cref="NameClaimRefusal.Unreachable"/>: the answer is unknown).</param>
    internal sealed record Refused(NameClaimRefusal Reason) : NameOwnerResult;
}

// bam.protocol#356 (interface PR pending) replaces this
/// <summary>
/// The one claim store for organization and brand names (threeheadz-tracker#94, revision 13, Name claims). Each call
/// is one conditional write, atomic on its own, and its result says whether it applied. Every write is idempotent for the
/// same tenant, order and undo, answering <see cref="NameClaimResult.Applied"/> with the current row.
/// </summary>
internal interface INameClaims
{
    /// <summary>Claims a free (or released) name for a tenant and order.</summary>
    Task<NameClaimResult> ClaimAsync(string name, NameKind kind, string tenantId, string orderKey, CancellationToken cancellationToken = default);

    /// <summary>The claim on a name, never null.</summary>
    Task<NameOwnerResult> OwnerAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Marks a name live before the caller's live event takes effect.</summary>
    Task<NameClaimResult> MarkLiveAsync(string name, string tenantId, NameMark mark, string? acceptanceId = null, CancellationToken cancellationToken = default);

    /// <summary>Removes the member mark one refused acceptance wrote.</summary>
    Task<NameClaimResult> RemoveMemberMarkAsync(string name, string tenantId, string acceptanceId, CancellationToken cancellationToken = default);

    /// <summary>Holds a name for the same customer: only for that tenant and order, with no mark but published. The held row records <paramref name="undoId"/>.</summary>
    Task<NameClaimResult> HoldAsync(string name, string tenantId, string orderKey, string undoId, CancellationToken cancellationToken = default);

    /// <summary>Says the undo holding the name has started removing: from here Unhold is refused with <see cref="NameClaimRefusal.UndoRemovalStarted"/>. Idempotent.</summary>
    Task<NameClaimResult> BeginUndoRemovalAsync(string name, string undoId, CancellationToken cancellationToken = default);

    /// <summary>Says the undo holding the name has finished. Until then Reclaim and Release are refused with <see cref="NameClaimRefusal.UndoUnfinished"/>. Idempotent.</summary>
    Task<NameClaimResult> FinishUndoAsync(string name, string undoId, CancellationToken cancellationToken = default);

    /// <summary>Gives a held name back to the same tenant and order, keeping its marks; refused once its undo started removing.</summary>
    Task<NameClaimResult> UnholdAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default);

    /// <summary>Takes back a name held for the order a corrected order corrects, with a new tenant.</summary>
    Task<NameClaimResult> ReclaimAsync(string name, string correctsOrderKey, string newTenantId, string newOrderKey, CancellationToken cancellationToken = default);

    /// <summary>Releases a name to everyone: only for that tenant and order, and only with no marks.</summary>
    Task<NameClaimResult> ReleaseAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default);
}
