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

    /// <summary>Who ran the step last: the signed-in owner's handle.</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>The order's content hash when the step last ran.</summary>
    public string ContentHash { get; set; } = string.Empty;
}
