namespace Bam.Catalog.Onboarding;

/// <summary>The order can't be applied as written, for the reason in the message. Nothing was changed.</summary>
public sealed class OnboardingRefusedException : Exception
{
    /// <summary>Refuses an order.</summary>
    /// <param name="message">Why, in words staff can act on.</param>
    public OnboardingRefusedException(string message) : base(message)
    {
    }
}

/// <summary>A step failed part-way; <see cref="Created"/> is what it made before failing, for undo to take back.</summary>
public sealed class OnboardingStepException : Exception
{
    /// <summary>Reports a failed step.</summary>
    /// <param name="message">What failed.</param>
    /// <param name="created">What the step made before failing.</param>
    /// <param name="inner">The cause, if any.</param>
    public OnboardingStepException(string message, IReadOnlyList<string> created, Exception? inner = null) : base(message, inner)
    {
        Created = created;
    }

    /// <summary>What the step made before failing.</summary>
    public IReadOnlyList<string> Created { get; }
}
