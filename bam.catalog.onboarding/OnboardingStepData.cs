using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding;

/// <summary>
/// The ledger's row for one step of one order, stored through a Bam.Data repository. <see cref="CreatedItems"/> holds
/// handles and host names, one per line, never a secret value.
/// </summary>
public class OnboardingStepData : KeyedAuditRepoData
{
    /// <summary>The order's key.</summary>
    [CompositeKey]
    public string OrderKey { get; set; } = string.Empty;

    /// <summary>The step's name.</summary>
    [CompositeKey]
    public string Step { get; set; } = string.Empty;

    /// <summary>The step's <see cref="OnboardingStepStatus"/>, by name.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>What the step created, one per line. (Not <c>Created</c>: the audit base class has that.)</summary>
    public string CreatedItems { get; set; } = string.Empty;

    /// <summary>Why the step failed, when it did.</summary>
    public string? Failure { get; set; }

    /// <summary>Who ran the step last: the owner's account id.</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>The order's content hash when the step last ran.</summary>
    public string ContentHash { get; set; } = string.Empty;
}

/// <summary>The ledger's row for one order: its normalised contents, their hash, the actor and the undo state.</summary>
public class OnboardingOrderData : KeyedAuditRepoData
{
    /// <summary>The order's key.</summary>
    [CompositeKey]
    [Bam.Data.Index(Unique = true)]
    public string OrderKey { get; set; } = string.Empty;

    /// <summary>The order's content hash.</summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>The order's normalised contents.</summary>
    public string NormalisedOrder { get; set; } = string.Empty;

    /// <summary>Who last applied or undid it: the owner's account id.</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>The <see cref="OnboardingUndoState"/>, by name.</summary>
    public string UndoState { get; set; } = string.Empty;

    /// <summary>The undo under way, or null.</summary>
    public string? UndoId { get; set; }
}
