namespace Bam.Catalog.Onboarding;

/// <summary>A live check's answer (threeheadz-tracker#94, revision 13, Name claims).</summary>
public enum LiveAnswer
{
    /// <summary>The customer is live by this source: undo is refused.</summary>
    Yes,

    /// <summary>Not live by this source.</summary>
    No,

    /// <summary>The source couldn't tell: undo is refused, as for yes.</summary>
    CantTell,
}

/// <summary>What a live check is asked about.</summary>
/// <param name="OrderKey">The order's key.</param>
/// <param name="OrganizationHandle">The organization's handle.</param>
/// <param name="TenantId">The tenant id the run claimed, when the ledger has it.</param>
public sealed record LiveCheckSubject(string OrderKey, string OrganizationHandle, string? TenantId);

/// <summary>
/// A source that can't write a live mark answers a check instead: does anything there show this customer has gone
/// live? Registered as a list (<c>IReadOnlyList&lt;ILiveCheck&gt;</c>); undo asks every one before it holds anything,
/// and again after.
/// </summary>
public interface ILiveCheck
{
    /// <summary>The source's name, as the level's settings list it (<see cref="OnboardingLiveSources"/>).</summary>
    string Source { get; }

    /// <summary>Answers for one customer. An exception counts as "didn't answer", which refuses undo.</summary>
    /// <param name="subject">The customer.</param>
    /// <returns>The answer.</returns>
    LiveAnswer Check(LiveCheckSubject subject);
}

/// <summary>
/// Which live sources the level's settings say exist. A source at this level that has no registered check, or that
/// throws, "didn't answer" and refuses undo; a source the settings say isn't at this level (billing before
/// threeheadz-platform#17) is skipped and reported as "not connected at this level", even when a check is registered
/// for it. The run refuses, when it's made, a source listed both at and not at the level, and two checks for one
/// source. Onboarding won't start until the settings are bound.
/// </summary>
/// <param name="AtThisLevel">The sources that exist here.</param>
/// <param name="NotAtThisLevel">The sources known not to be connected here.</param>
public sealed record OnboardingLiveSources(IReadOnlyList<string> AtThisLevel, IReadOnlyList<string> NotAtThisLevel)
{
    /// <summary>The level has no live sources, said explicitly: only registered checks are asked.</summary>
    public static OnboardingLiveSources None { get; } = new OnboardingLiveSources(Array.Empty<string>(), Array.Empty<string>());
}
