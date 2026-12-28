using Bam.Test;

namespace Bam.Catalog.Onboarding.Tests.Unit;

/// <summary>
/// Live sources fail closed (bam.catalog#7 review round 1): a run won't be made with two checks for one source, of
/// which undo would ask only one, or with a source the settings list both at and not at the level.
/// </summary>
[UnitTestMenu("Live source settings Should", Selector = "livesettings")]
public class LiveSourceSettingsShould : UnitTestMenuContainer
{
    [UnitTest]
    public void RefuseSettingsThatWouldLeaveACheckUnasked()
    {
        When.A<LiveSourceSettingsShould>("makes runs with two billing checks, billing listed at and not at the level, and sound settings", () => this, _ =>
        {
            List<string> calls = new List<string>();
            IOnboardingStep[] steps = new IOnboardingStep[] { new RecordingStep("one", calls) };
            string twoChecks = OnboardingStores.Catch(() => new OnboardingRun(steps, new MemoryOnboardingLedger(), new ILiveCheck[] { new FixedLiveCheck("billing", LiveAnswer.No), new FixedLiveCheck("billing", LiveAnswer.Yes) }, OnboardingLiveSources.None));
            string both = OnboardingStores.Catch(() => new OnboardingRun(steps, new MemoryOnboardingLedger(), new ILiveCheck[] { new FixedLiveCheck("billing", LiveAnswer.No) }, new OnboardingLiveSources(new[] { "membership", "billing" }, new[] { "billing" })));
            string sound = OnboardingStores.Catch(() => new OnboardingRun(steps, new MemoryOnboardingLedger(), new ILiveCheck[] { new FixedLiveCheck("membership", LiveAnswer.No) }, new OnboardingLiveSources(new[] { "membership" }, new[] { "billing" })));
            return new SettingsOutcome(twoChecks, both, sound);
        })
        .TheTest
        .ShouldPass<SettingsOutcome>((because, outcome) =>
        {
            because.ItsTrue($"two checks for one source are refused ({outcome.TwoChecks})", outcome.TwoChecks == "ArgumentException: Two live checks share the source billing; undo would ask only one of them. (Parameter 'liveChecks')");
            because.ItsTrue($"a source both at and not at the level is refused ({outcome.Both})", outcome.Both == "ArgumentException: The live source billing is listed both at and not at this level. (Parameter 'liveSources')");
            because.ItsTrue($"sound settings are accepted ({outcome.Sound})", outcome.Sound == "no exception");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record SettingsOutcome(string TwoChecks, string Both, string Sound);
}
