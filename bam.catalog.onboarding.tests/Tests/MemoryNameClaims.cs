namespace Bam.Catalog.Onboarding.Tests;

// bam.protocol#356 (interface PR pending) replaces this: a test double of the pinned INameClaims contract, kept to its
// rules so the steps are tested against the behaviour framework will ship.
/// <summary>
/// An in-memory claim store. Each call is one conditional write under one lock. Hold applies only for that tenant and
/// order with no mark but published; release only with no marks; reclaim only while held for the order it corrects;
/// unhold only while held by the same tenant and order, back to claimed with its marks, and idempotent. An unreachable
/// store refuses with <see cref="NameClaimRefusal.Unreachable"/> and never throws.
/// </summary>
internal sealed class MemoryNameClaims : INameClaims
{
    private readonly object _lock = new object();
    private readonly Dictionary<string, NameClaim> _claims = new Dictionary<string, NameClaim>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _reserved = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>When true, every call answers as a store that can't be reached.</summary>
    public bool Unreachable { get; set; }

    /// <summary>How many changes applied.</summary>
    public int Writes { get; private set; }

    /// <summary>Every call, in order, as "Method name".</summary>
    public List<string> Calls { get; } = new List<string>();

    /// <summary>Keeps a name for one order (a customer promised it before their level has organizations).</summary>
    public void Reserve(string name, string forOrderKey) => _reserved[name] = forOrderKey;

    /// <summary>Puts a claim in place directly, as a test's starting state.</summary>
    public void Put(NameClaim claim)
    {
        lock (_lock)
        {
            _claims[claim.Name] = claim;
        }
    }

    /// <summary>The claim as it stands, or null.</summary>
    public NameClaim? Peek(string name)
    {
        lock (_lock)
        {
            return _claims.TryGetValue(name, out NameClaim? claim) ? claim : null;
        }
    }

    public Task<NameClaimResult> ClaimAsync(string name, NameKind kind, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Claim " + name, () =>
        {
            if (!HostLabel.TryParse(name, out _))
            {
                return Refuse(NameClaimRefusal.InvalidName, null);
            }
            if (_reserved.TryGetValue(name, out string? keptFor) && keptFor != orderKey)
            {
                return Refuse(NameClaimRefusal.Reserved, null);
            }
            if (_claims.TryGetValue(name, out NameClaim? current))
            {
                switch (current.State)
                {
                    case NameClaimState.Retired:
                        return Refuse(NameClaimRefusal.Retired, current);
                    case NameClaimState.Held:
                        return Refuse(NameClaimRefusal.Held, current);
                    case NameClaimState.Claimed:
                        return Refuse(NameClaimRefusal.AlreadyClaimed, current);
                }
            }
            // A free name is one insert; a released one is one conditional update.
            return Set(new NameClaim(name, kind, tenantId, orderKey, NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), DateTime.UtcNow));
        });

    public Task<NameClaim?> OwnerAsync(string name, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            Calls.Add("Owner " + name);
            // The contract has no refusal here; an unreachable store gives no claim, and every caller fails closed on that.
            return Task.FromResult(Unreachable ? null : (_claims.TryGetValue(name, out NameClaim? claim) ? claim : null));
        }
    }

    public Task<NameClaimResult> MarkLiveAsync(string name, string tenantId, NameMark mark, string? acceptanceId = null, CancellationToken cancellationToken = default) =>
        Write("MarkLive " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.State == NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.Held, current);
            }
            if (current.State != NameClaimState.Claimed)
            {
                return Refuse(current.State == NameClaimState.Retired ? NameClaimRefusal.Retired : NameClaimRefusal.NotOwner, current);
            }
            List<NameMarkEntry> marks = current.Marks.ToList();
            marks.Add(new NameMarkEntry(mark, "test", acceptanceId, DateTime.UtcNow));
            return Set(current with { Marks = marks, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> RemoveMemberMarkAsync(string name, string tenantId, string acceptanceId, CancellationToken cancellationToken = default) =>
        Write("RemoveMemberMark " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            List<NameMarkEntry> marks = current.Marks.Where(entry => !(entry.Mark == NameMark.Member && entry.AcceptanceId == acceptanceId)).ToList();
            return Set(current with { Marks = marks, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> HoldAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Hold " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.OrderKey != orderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (current.State == NameClaimState.Held)
            {
                return new NameClaimResult.Applied(current);
            }
            if (current.State != NameClaimState.Claimed)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.Marks.Any(entry => entry.Mark != NameMark.Published))
            {
                return Refuse(NameClaimRefusal.HasMarks, current);
            }
            return Set(current with { State = NameClaimState.Held, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> UnholdAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Unhold " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.OrderKey != orderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (current.State == NameClaimState.Claimed)
            {
                return new NameClaimResult.Applied(current);
            }
            if (current.State != NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.NotHeld, current);
            }
            return Set(current with { State = NameClaimState.Claimed, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> ReclaimAsync(string name, string correctsOrderKey, string newTenantId, string newOrderKey, CancellationToken cancellationToken = default) =>
        Write("Reclaim " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.State != NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.NotHeld, current);
            }
            if (current.OrderKey != correctsOrderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            return Set(current with { TenantId = newTenantId, OrderKey = newOrderKey, State = NameClaimState.Claimed, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> ReleaseAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Release " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.OrderKey != orderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (current.Marks.Count > 0)
            {
                return Refuse(NameClaimRefusal.HasMarks, current);
            }
            return Set(current with { State = NameClaimState.Released, UpdatedUtc = DateTime.UtcNow });
        });

    private Task<NameClaimResult> Write(string call, Func<NameClaimResult> change)
    {
        lock (_lock)
        {
            Calls.Add(call);
            return Task.FromResult(Unreachable ? new NameClaimResult.Refused(NameClaimRefusal.Unreachable, null) : change());
        }
    }

    private NameClaimResult Set(NameClaim claim)
    {
        _claims[claim.Name] = claim;
        Writes++;
        return new NameClaimResult.Applied(claim);
    }

    private static NameClaimResult Refuse(NameClaimRefusal reason, NameClaim? current) => new NameClaimResult.Refused(reason, current);
}
