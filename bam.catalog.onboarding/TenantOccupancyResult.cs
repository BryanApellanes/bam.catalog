// Local copy of bam.protocol's bam.protocol.data/Claims/TenantOccupancyResult.cs (bam.protocol#373), kept identical below this
// comment, with its round-2 doc wording: delete this file when this project takes a bam.protocol that ships it (the two
// clash in this namespace).
namespace Bam.Protocol.Claims;

/// <summary>
/// What <see cref="ITenantOccupancy.ReadAsync"/> gives back. It is never null and never throws for an outage
/// (bam.protocol#356).
/// </summary>
/// <remarks>
/// A caller deciding whether it may remove a tenant must treat <see cref="Unreadable"/> as <see cref="HoldsPeople"/>
/// (fail closed): only <see cref="Empty"/> lets a removal go ahead.
/// </remarks>
public abstract record TenantOccupancyResult
{
    /// <summary>Whether the tenant may be treated as holding people. True for <see cref="HoldsPeople"/> and, failing
    /// closed, for <see cref="Unreadable"/>; false only for <see cref="Empty"/>.</summary>
    public abstract bool MayHoldPeople { get; }

    /// <summary>
    /// The tenant holds no members, admins, operators or pending acceptances. A well-formed id the store doesn't know
    /// is empty too. Open invitations don't count.
    /// </summary>
    public sealed record Empty : TenantOccupancyResult
    {
        /// <inheritdoc />
        public override bool MayHoldPeople => false;
    }

    /// <summary>
    /// The tenant still holds people.
    /// </summary>
    /// <param name="Members">How many members it holds.</param>
    /// <param name="Admins">How many admins it holds.</param>
    /// <param name="Operators">How many operators it holds.</param>
    /// <param name="PendingAcceptances">How many acceptances are pending: people who accepted and are waiting for the
    /// owner's signature. An open invitation nobody has accepted isn't counted.</param>
    public sealed record HoldsPeople(int Members, int Admins, int Operators, int PendingAcceptances) : TenantOccupancyResult
    {
        /// <inheritdoc />
        public override bool MayHoldPeople => true;
    }

    /// <summary>
    /// No answer could be read: the store that keeps memberships couldn't be reached, the id isn't well formed, or the
    /// caller may not read it. Treat it as <see cref="HoldsPeople"/>.
    /// </summary>
    public sealed record Unreadable : TenantOccupancyResult
    {
        /// <inheritdoc />
        public override bool MayHoldPeople => true;
    }
}
