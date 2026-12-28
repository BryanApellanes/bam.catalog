using Bam.Protocol.Claims;
namespace Bam.Catalog.Onboarding.Tests;

// A test double of bam.protocol's INameClaims (bam.protocol#361), kept to its rules so the steps are tested against the
// behaviour the real store (bam.protocol#356) will have.
/// <summary>
/// An in-memory claim store. Each call is one conditional write under one lock, idempotent for the same tenant, order
/// and undo. Hold applies only for that tenant and order with no mark but published, and records its undo; once that
/// undo begins removing, Unhold is refused with <see cref="NameClaimRefusal.UndoRemovalStarted"/>, and until it
/// finishes, Reclaim and Release are refused with <see cref="NameClaimRefusal.UndoUnfinished"/>. Release applies only
/// with no marks; reclaim only while held for the order it corrects; unhold only while held by the same tenant and
/// order, back to claimed with its marks. An unreachable store refuses with <see cref="NameClaimRefusal.Unreachable"/>
/// and never throws. Every write that names a tenant refuses one that isn't a lowercase 26-character ULID
/// (<see cref="TenantIds.IsValid"/>) with <see cref="NameClaimRefusal.InvalidTenantId"/>, and an organization's tenant
/// id may be shared only by its own brands, claimed for the same order.
/// </summary>
internal sealed class MemoryNameClaims : INameClaims
{
    private readonly object _lock = new object();
    private readonly Dictionary<string, NameClaim> _claims = new Dictionary<string, NameClaim>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _reserved = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, NameUndo> _undos = new Dictionary<string, NameUndo>(StringComparer.Ordinal);
    // Which organization a tenant id belongs to, which order first used it, and the ids a past holder gave up: an id is
    // never used by another holder (bam.protocol#361 round 2).
    private readonly Dictionary<string, string> _tenantOrganizations = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tenantOrders = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> _spentTenants = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _refusedAcceptances = new HashSet<string>(StringComparer.Ordinal);
    private string? _crashAfter;
    private string? _crashBefore;
    private string? _deferNext;
    private string? _landBefore;
    private string? _deferredCall;
    private Func<NameClaimResult>? _deferred;
    private string? _muteAfter;
    private string? _muteName;
    private string? _mutedName;

    /// <summary>When true, every call answers as a store that can't be reached.</summary>
    public bool Unreachable { get; set; }

    /// <summary>How many changes applied.</summary>
    public int Writes { get; private set; }

    /// <summary>Every call, in order, as "Method name".</summary>
    public List<string> Calls { get; } = new List<string>();

    /// <summary>Keeps a name for one order (a customer promised it before their level has organizations).</summary>
    public void Reserve(string name, string forOrderKey) => _reserved[name] = forOrderKey;

    /// <summary>Records an acceptance as refused, as the owner's refusal does: a member mark for it is then MarkNotAllowed.</summary>
    /// <param name="acceptanceId">The refused acceptance.</param>
    public void RefuseAcceptance(string acceptanceId)
    {
        lock (_lock)
        {
            _refusedAcceptances.Add(acceptanceId);
        }
    }

    /// <summary>
    /// The next call whose "Method name" starts with <paramref name="call"/> applies, then throws, as if the process
    /// running it died before it heard the answer.
    /// </summary>
    public void CrashAfter(string call) => _crashAfter = call;

    /// <summary>The run dies just before the first write starting with <paramref name="call"/> lands, as a process stopped
    /// between recording what it meant to do and doing it.</summary>
    public void CrashBefore(string call) => _crashBefore = call;

    /// <summary>
    /// The next write starting with <paramref name="call"/> answers <see cref="NameClaimRefusal.Unreachable"/> without
    /// applying, as a reply that was lost; the write itself is kept and lands later (<see cref="LandDeferredBefore"/>),
    /// as the contract allows ("it may have landed").
    /// </summary>
    public void Defer(string call) => _deferNext = call;

    /// <summary>The write <see cref="Defer"/> kept lands just before the next call starting with <paramref name="call"/>.</summary>
    public void LandDeferredBefore(string call) => _landBefore = call;

    /// <summary>Every write whose "Method name" is exactly this answers <see cref="NameClaimRefusal.Unreachable"/> without applying, until set to null.</summary>
    public string? UnansweredWrite { get; set; }

    /// <summary>Once a call starting with <paramref name="call"/> has been made, every read of <paramref name="name"/> answers <see cref="NameClaimRefusal.Unreachable"/>.</summary>
    public void MuteOwnerAfter(string call, string name)
    {
        _muteAfter = call;
        _muteName = name;
    }

    /// <summary>Puts a claim in place directly, as a test's starting state.</summary>
    public void Put(NameClaim claim)
    {
        lock (_lock)
        {
            _claims[claim.Name] = claim with { Undo = UndoRecord(claim.Name) };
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

    /// <summary>The undo recorded on a name, or null.</summary>
    public NameUndo? UndoOf(string name)
    {
        lock (_lock)
        {
            return _undos.TryGetValue(name, out NameUndo? undo) ? undo : null;
        }
    }

    public Task<NameClaimResult> ClaimAsync(string name, NameKind kind, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Claim " + name, () =>
        {
            if (!HostLabel.TryParse(name, out _))
            {
                return Refuse(NameClaimRefusal.InvalidName, null);
            }
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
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
                        return current.TenantId == tenantId && current.OrderKey == orderKey && current.Kind == kind
                            ? new NameClaimResult.Applied(current)
                            : Refuse(NameClaimRefusal.AlreadyClaimed, current);
                }
            }
            // A free name is one insert; a released one is one conditional update, never a repeat.
            if (!TenantFree(tenantId, name, kind, orderKey))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, current);
            }
            _undos.Remove(name);
            Take(tenantId, name, kind, orderKey);
            return Set(new NameClaim(name, kind, tenantId, orderKey, NameClaimState.Claimed, Array.Empty<NameMarkEntry>(), null, DateTime.UtcNow));
        });

    public Task<NameOwnerResult> OwnerAsync(string name, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            Calls.Add("Owner " + name);
            if (Unreachable || (_mutedName is not null && name == _mutedName))
            {
                return Task.FromResult<NameOwnerResult>(new NameOwnerResult.Refused(NameClaimRefusal.Unreachable));
            }
            if (!HostLabel.TryParse(name, out _))
            {
                return Task.FromResult<NameOwnerResult>(new NameOwnerResult.Refused(NameClaimRefusal.InvalidName));
            }
            return Task.FromResult<NameOwnerResult>(_claims.TryGetValue(name, out NameClaim? claim) ? new NameOwnerResult.Found(claim) : new NameOwnerResult.NoClaim());
        }
    }

    public Task<NameClaimResult> MarkLiveAsync(string name, string tenantId, NameMark mark, string? acceptanceId, CancellationToken cancellationToken = default) =>
        Write("MarkLive " + name, () =>
        {
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.State == NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.Held, current);
            }
            if (current.State != NameClaimState.Claimed)
            {
                return Refuse(current.State == NameClaimState.Retired ? NameClaimRefusal.Retired : NameClaimRefusal.NotClaimed, current);
            }
            // A member mark needs an acceptance, and not a refused one.
            if (mark == NameMark.Member && (string.IsNullOrWhiteSpace(acceptanceId) || _refusedAcceptances.Contains(acceptanceId)))
            {
                return Refuse(NameClaimRefusal.MarkNotAllowed, current);
            }
            if (current.Marks.Any(entry => entry.Mark == mark && entry.AcceptanceId == acceptanceId))
            {
                return new NameClaimResult.Applied(current);
            }
            List<NameMarkEntry> marks = current.Marks.ToList();
            marks.Add(new NameMarkEntry(mark, "test", acceptanceId, DateTime.UtcNow));
            return Set(current with { Marks = marks, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> RemoveMemberMarkAsync(string name, string tenantId, string acceptanceId, CancellationToken cancellationToken = default) =>
        Write("RemoveMemberMark " + name, () =>
        {
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current) || current.State == NameClaimState.Released)
            {
                return Refuse(NameClaimRefusal.NotClaimed, current);
            }
            if (current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            // Only a refused acceptance's mark goes; a signed acceptance's mark is never removed.
            if (!_refusedAcceptances.Contains(acceptanceId))
            {
                return Refuse(NameClaimRefusal.AcceptanceNotRefused, current);
            }
            List<NameMarkEntry> marks = current.Marks.Where(entry => !(entry.Mark == NameMark.Member && entry.AcceptanceId == acceptanceId)).ToList();
            return marks.Count == current.Marks.Count ? new NameClaimResult.Applied(current) : Set(current with { Marks = marks, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> HoldAsync(string name, string tenantId, string orderKey, string undoId, CancellationToken cancellationToken = default) =>
        Write("Hold " + name, () =>
        {
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.OrderKey != orderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (current.State == NameClaimState.Held)
            {
                // The same undo holding again is the same write; another undo can't take over the hold.
                return _undos.TryGetValue(name, out NameUndo? holding) && holding.UndoId == undoId
                    ? new NameClaimResult.Applied(current)
                    : Refuse(NameClaimRefusal.WrongUndo, current);
            }
            if (current.State != NameClaimState.Claimed)
            {
                return Refuse(NameClaimRefusal.NotClaimed, current);
            }
            if (current.Marks.Any(entry => entry.Mark != NameMark.Published))
            {
                return Refuse(NameClaimRefusal.HasMarks, current);
            }
            _undos[name] = new NameUndo(undoId, false, false, DateTime.UtcNow);
            return Set(current with { State = NameClaimState.Held, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> BeginUndoRemovalAsync(string name, string undoId, CancellationToken cancellationToken = default) =>
        Write("BeginUndoRemoval " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.State != NameClaimState.Held || !_undos.TryGetValue(name, out NameUndo? undo))
            {
                return Refuse(NameClaimRefusal.NotHeld, current);
            }
            if (undo.UndoId != undoId)
            {
                return Refuse(NameClaimRefusal.WrongUndo, current);
            }
            if (undo.RemovalStarted)
            {
                return new NameClaimResult.Applied(current);
            }
            _undos[name] = undo with { RemovalStarted = true };
            return Set(current with { UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> FinishUndoAsync(string name, string undoId, CancellationToken cancellationToken = default) =>
        Write("FinishUndo " + name, () =>
        {
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (!_undos.TryGetValue(name, out NameUndo? undo) || current.State != NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.NotHeld, current);
            }
            if (undo.UndoId != undoId)
            {
                return Refuse(NameClaimRefusal.WrongUndo, current);
            }
            if (!undo.RemovalStarted)
            {
                // An undo finishes only after it began removing.
                return Refuse(NameClaimRefusal.UndoRemovalNotStarted, current);
            }
            if (undo.Finished)
            {
                return new NameClaimResult.Applied(current);
            }
            _undos[name] = undo with { Finished = true };
            return Set(current with { UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> UnholdAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Unhold " + name, () =>
        {
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.TenantId != tenantId)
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
            if (_undos.TryGetValue(name, out NameUndo? undo) && undo.RemovalStarted)
            {
                return Refuse(NameClaimRefusal.UndoRemovalStarted, current);
            }
            _undos.Remove(name);
            return Set(current with { State = NameClaimState.Claimed, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> ReclaimAsync(string name, string correctsOrderKey, string newTenantId, string newOrderKey, CancellationToken cancellationToken = default) =>
        Write("Reclaim " + name, () =>
        {
            if (!TenantIds.IsValid(newTenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.State == NameClaimState.Claimed && current.TenantId == newTenantId && current.OrderKey == newOrderKey)
            {
                return new NameClaimResult.Applied(current);
            }
            if (current.State != NameClaimState.Held)
            {
                return Refuse(NameClaimRefusal.NotHeld, current);
            }
            if (current.OrderKey != correctsOrderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (_undos.TryGetValue(name, out NameUndo? undo) && !undo.Finished)
            {
                return Refuse(NameClaimRefusal.UndoUnfinished, current);
            }
            if (!TenantFree(newTenantId, name, current.Kind, newOrderKey))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, current);
            }
            _undos.Remove(name);
            GiveUp(current);
            Take(newTenantId, name, current.Kind, newOrderKey);
            return Set(current with { TenantId = newTenantId, OrderKey = newOrderKey, State = NameClaimState.Claimed, UpdatedUtc = DateTime.UtcNow });
        });

    public Task<NameClaimResult> ReleaseAsync(string name, string tenantId, string orderKey, CancellationToken cancellationToken = default) =>
        Write("Release " + name, () =>
        {
            if (!TenantIds.IsValid(tenantId))
            {
                return Refuse(NameClaimRefusal.InvalidTenantId, null);
            }
            if (!_claims.TryGetValue(name, out NameClaim? current))
            {
                return Refuse(NameClaimRefusal.NotClaimed, null);
            }
            if (current.TenantId != tenantId)
            {
                return Refuse(NameClaimRefusal.NotOwner, current);
            }
            if (current.OrderKey != orderKey)
            {
                return Refuse(NameClaimRefusal.WrongOrder, current);
            }
            if (current.State == NameClaimState.Released)
            {
                return new NameClaimResult.Applied(current);
            }
            if (current.Marks.Count > 0)
            {
                return Refuse(NameClaimRefusal.HasMarks, current);
            }
            if (_undos.TryGetValue(name, out NameUndo? undo) && !undo.Finished)
            {
                return Refuse(NameClaimRefusal.UndoUnfinished, current);
            }
            _undos.Remove(name);
            GiveUp(current);
            return Set(current with { State = NameClaimState.Released, UpdatedUtc = DateTime.UtcNow });
        });

    private Task<NameClaimResult> Write(string call, Func<NameClaimResult> change)
    {
        lock (_lock)
        {
            Calls.Add(call);
            if (_crashBefore is not null && call.StartsWith(_crashBefore, StringComparison.Ordinal))
            {
                _crashBefore = null;
                throw new InvalidOperationException($"The run died before {call}.");
            }
            if (_deferred is not null && _landBefore is not null && call.StartsWith(_landBefore, StringComparison.Ordinal))
            {
                Func<NameClaimResult> landing = _deferred;
                Calls.Add("Landed " + _deferredCall);
                _deferred = null;
                _landBefore = null;
                landing();
            }
            if (UnansweredWrite is not null && call == UnansweredWrite)
            {
                return Task.FromResult<NameClaimResult>(new NameClaimResult.Refused(NameClaimRefusal.Unreachable, null));
            }
            if (_deferNext is not null && call.StartsWith(_deferNext, StringComparison.Ordinal))
            {
                _deferNext = null;
                _deferred = change;
                _deferredCall = call;
                return Task.FromResult<NameClaimResult>(new NameClaimResult.Refused(NameClaimRefusal.Unreachable, null));
            }
            NameClaimResult result = Unreachable ? new NameClaimResult.Refused(NameClaimRefusal.Unreachable, null)
                : _claims.TryGetValue(call[(call.IndexOf(' ') + 1)..], out NameClaim? row) && row.State == NameClaimState.Retired ? Refuse(NameClaimRefusal.Retired, row)
                : change();
            if (_muteAfter is not null && call.StartsWith(_muteAfter, StringComparison.Ordinal))
            {
                _mutedName = _muteName;
                _muteAfter = null;
            }
            if (_crashAfter is not null && call.StartsWith(_crashAfter, StringComparison.Ordinal))
            {
                _crashAfter = null;
                throw new InvalidOperationException($"The run died after {call}.");
            }
            return Task.FromResult(result);
        }
    }

    private NameClaimResult Set(NameClaim claim)
    {
        claim = claim with { Undo = UndoRecord(claim.Name) };
        _claims[claim.Name] = claim;
        Writes++;
        return new NameClaimResult.Applied(claim);
    }

    // The claim carries the undo as the store will (bam.protocol#361): stage from the double's own record, none once cleared.
    private NameClaimUndo? UndoRecord(string name) =>
        _undos.TryGetValue(name, out NameUndo? undo)
            ? new NameClaimUndo(undo.UndoId, undo.Finished ? NameUndoStage.Finished : undo.RemovalStarted ? NameUndoStage.Removing : NameUndoStage.Holding, undo.HeldUtc)
            : null;

    // An organization's tenant id is its own and its brands' (claimed for the same order); once a holder gives a name
    // up, its id is spent.
    private bool TenantFree(string tenantId, string name, NameKind kind, string orderKey)
    {
        if (_spentTenants.Contains(tenantId))
        {
            return false;
        }
        if (_tenantOrders.TryGetValue(tenantId, out string? usedBy) && usedBy != orderKey)
        {
            // Another organization's id, or its brand's.
            return false;
        }
        return kind != NameKind.Organization || !_tenantOrganizations.TryGetValue(tenantId, out string? organization) || organization == name;
    }

    private void Take(string tenantId, string name, NameKind kind, string orderKey)
    {
        _tenantOrders.TryAdd(tenantId, orderKey);
        if (kind == NameKind.Organization)
        {
            _tenantOrganizations[tenantId] = name;
        }
    }

    private void GiveUp(NameClaim claim)
    {
        if (claim.Kind == NameKind.Organization)
        {
            _spentTenants.Add(claim.TenantId);
        }
    }

    private static NameClaimResult Refuse(NameClaimRefusal reason, NameClaim? current) => new NameClaimResult.Refused(reason, current);
}

/// <summary>The undo the double records on a held name.</summary>
/// <param name="UndoId">The undo holding the name.</param>
/// <param name="RemovalStarted">Whether it began removing.</param>
/// <param name="Finished">Whether it finished.</param>
/// <param name="HeldUtc">When the undo held the name.</param>
internal sealed record NameUndo(string UndoId, bool RemovalStarted, bool Finished, DateTime HeldUtc);
