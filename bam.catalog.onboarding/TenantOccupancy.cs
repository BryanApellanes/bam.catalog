namespace Bam.Protocol.Claims;

// Local copy: delete this file when bam.protocol ships ITenantOccupancy and TenantOccupancyResult in
// bam.protocol.data/Claims. The names and shapes match it, so the swap is only the deletion.
/// <summary>
/// Reads whether an organization holds people, changing nothing. Onboarding's undo asks it before removing anything,
/// so an organization with people loses nothing.
/// </summary>
public interface ITenantOccupancy
{
    /// <summary>Reads who the tenant's organization holds.</summary>
    /// <param name="tenantId">The organization's tenant id.</param>
    /// <returns><see cref="TenantOccupancyResult.Empty"/>, <see cref="TenantOccupancyResult.HoldsPeople"/> with the
    /// counts, or <see cref="TenantOccupancyResult.Unreadable"/>; never null.</returns>
    Task<TenantOccupancyResult> ReadAsync(string tenantId);
}

/// <summary>What <see cref="ITenantOccupancy.ReadAsync"/> gives back.</summary>
public abstract record TenantOccupancyResult
{
    /// <summary>The organization holds no people and no pending acceptances.</summary>
    public sealed record Empty : TenantOccupancyResult;

    /// <summary>The organization holds people or pending acceptances.</summary>
    /// <param name="Members">Members.</param>
    /// <param name="Admins">Administrators.</param>
    /// <param name="Operators">Operators.</param>
    /// <param name="PendingAcceptances">Invitations accepted and not yet completed.</param>
    public sealed record HoldsPeople(int Members, int Admins, int Operators, int PendingAcceptances) : TenantOccupancyResult;

    /// <summary>The store couldn't be read: whoever asks must treat it as holding people.</summary>
    public sealed record Unreadable : TenantOccupancyResult;
}
