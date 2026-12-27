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
/// <param name="UpdatedUtc">When it last changed (when it was held, for a held claim).</param>
internal sealed record NameClaim(string Name, NameKind Kind, string TenantId, string OrderKey, NameClaimState State, IReadOnlyList<NameMarkEntry> Marks, DateTime UpdatedUtc);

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

    /// <summary>It belongs to another tenant.</summary>
    NotOwner,

    /// <summary>It belongs to another order.</summary>
    WrongOrder,

    /// <summary>It carries marks that forbid the change.</summary>
    HasMarks,

    /// <summary>An undo of its order is unfinished.</summary>
    UndoUnfinished,

    /// <summary>The calling service may not make this change.</summary>
    CallerNotAllowed,

    /// <summary>The calling service may not write this mark.</summary>
    MarkNotAllowed,

    /// <summary>The claim store didn't answer. Never approved locally.</summary>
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
/// <summary>
/// The one claim store for organization and brand names (threeheadz-tracker#94, revision 13, Name claims). Each call
/// is one conditional write, atomic on its own, and its result says whether it applied.
/// </summary>
internal interface INameClaims
{
    /// <summary>Claims a free (or released) name for a tenant and order.</summary>
    Task<NameClaimResult> ClaimAsync(string name, NameKind kind, string tenantId, string orderKey, CancellationToken cancellationToken = default);

    /// <summary>The claim on a name, or null when there is none.</summary>
    Task<NameClaim?> OwnerAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Marks a name live before the caller's live event takes effect.</summary>
    Task<NameClaimResult> MarkLiveAsync(string name, string tenantId, NameMark mark, string? acceptanceId = null, CancellationToken cancellationToken = default);

    /// <summary>Removes the member mark one refused acceptance wrote.</summary>
    Task<NameClaimResult> RemoveMemberMarkAsync(string name, string tenantId, string acceptanceId, CancellationToken cancellationToken = default);

    /// <summary>Holds a name for the same customer: only for that tenant and order, with no mark but published.</summary>
    Task<NameClaimResult> HoldAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default);

    /// <summary>Gives a held name back to the same tenant and order, keeping its marks.</summary>
    Task<NameClaimResult> UnholdAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default);

    /// <summary>Takes back a name held for the order a corrected order corrects, with a new tenant.</summary>
    Task<NameClaimResult> ReclaimAsync(string name, string correctsOrderKey, string newTenantId, string newOrderKey, CancellationToken cancellationToken = default);

    /// <summary>Releases a name to everyone: only for that tenant and order, and only with no marks.</summary>
    Task<NameClaimResult> ReleaseAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default);
}
