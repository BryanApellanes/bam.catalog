using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// Keeps the onboarding ledger in a Bam.Data repository: one row per order and step. A write the store refuses throws,
/// so a run never carries on as if it were recorded (a <see cref="DaoRepository"/> answers a refused write with null or
/// false rather than throwing).
/// </summary>
public sealed class RepositoryOnboardingLedger : IOnboardingLedger
{
    private readonly IRepository _repository;

    /// <summary>Keeps the ledger in the given repository.</summary>
    /// <param name="repository">The repository.</param>
    public RepositoryOnboardingLedger(IRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    /// <inheritdoc />
    public void Record(OnboardingStepRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        string created = string.Join("\n", record.Created);
        OnboardingStepData? existing = Rows(record.OrderKey).FirstOrDefault(row => row.Step == record.Step);
        if (existing is null)
        {
            if (_repository.Create(new OnboardingStepData { OrderKey = record.OrderKey, Step = record.Step, Status = record.Status.ToString(), CreatedItems = created, Failure = record.Failure, Actor = record.Actor, ContentHash = record.ContentHash }) is null)
            {
                throw Refused($"the {record.Step} step of {record.OrderKey}");
            }
            return;
        }
        existing.Status = record.Status.ToString();
        existing.CreatedItems = created;
        existing.Failure = record.Failure;
        existing.Actor = record.Actor;
        existing.ContentHash = record.ContentHash;
        if (_repository.Update(existing) is null)
        {
            throw Refused($"the {record.Step} step of {record.OrderKey}");
        }
    }

    /// <inheritdoc />
    public OnboardingStepRecord? Find(string orderKey, string step) =>
        Find(orderKey).FirstOrDefault(record => record.Step == step);

    /// <inheritdoc />
    public IReadOnlyList<OnboardingStepRecord> Find(string orderKey) =>
        Rows(orderKey).Select(ToRecord).ToList();

    /// <inheritdoc />
    public void RecordOrder(OnboardingOrderRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        OnboardingOrderData? existing = OrderRows(record.OrderKey).FirstOrDefault();
        if (existing is null)
        {
            if (_repository.Create(new OnboardingOrderData { OrderKey = record.OrderKey, ContentHash = record.ContentHash, NormalisedOrder = record.NormalisedOrder, Actor = record.Actor, UndoState = record.UndoState.ToString(), UndoId = record.UndoId }) is null)
            {
                throw Refused($"the order {record.OrderKey}");
            }
            return;
        }
        existing.ContentHash = record.ContentHash;
        existing.NormalisedOrder = record.NormalisedOrder;
        existing.Actor = record.Actor;
        existing.UndoState = record.UndoState.ToString();
        existing.UndoId = record.UndoId;
        if (_repository.Update(existing) is null)
        {
            throw Refused($"the order {record.OrderKey}");
        }
    }

    /// <inheritdoc />
    public void ClearSteps(string orderKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderKey);
        foreach (OnboardingStepData row in Rows(orderKey).ToList())
        {
            if (!_repository.Delete(row))
            {
                throw Refused($"clearing the {row.Step} step of {orderKey}");
            }
        }
    }

    private InvalidOperationException Refused(string what) =>
        new InvalidOperationException($"The store refused {what}: {_repository.LastException?.Message ?? "no reason given"}");

    /// <inheritdoc />
    public OnboardingOrderRecord? FindOrder(string orderKey)
    {
        OnboardingOrderData? row = OrderRows(orderKey).FirstOrDefault();
        return row is null
            ? null
            : new OnboardingOrderRecord(row.OrderKey, row.ContentHash ?? string.Empty, row.NormalisedOrder ?? string.Empty, row.Actor ?? string.Empty, Enum.TryParse(row.UndoState, out OnboardingUndoState state) ? state : OnboardingUndoState.None) { UndoId = string.IsNullOrEmpty(row.UndoId) ? null : row.UndoId };
    }

    private IEnumerable<OnboardingOrderData> OrderRows(string orderKey) =>
        _repository.Query<OnboardingOrderData>((Func<OnboardingOrderData, bool>)(row => row.OrderKey == orderKey));

    private IEnumerable<OnboardingStepData> Rows(string orderKey) =>
        _repository.Query<OnboardingStepData>((Func<OnboardingStepData, bool>)(row => row.OrderKey == orderKey));

    private static OnboardingStepRecord ToRecord(OnboardingStepData row) =>
        new OnboardingStepRecord(
            row.OrderKey,
            row.Step,
            Enum.TryParse(row.Status, out OnboardingStepStatus status) ? status : OnboardingStepStatus.Started,
            string.IsNullOrEmpty(row.CreatedItems) ? Array.Empty<string>() : row.CreatedItems.Split('\n'),
            row.Failure,
            row.Actor ?? string.Empty,
            row.ContentHash ?? string.Empty);
}
