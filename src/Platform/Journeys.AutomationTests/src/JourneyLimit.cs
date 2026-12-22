using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;
using TUnit.Core.Interfaces;

namespace _42.Platform.Journeys.AutomationTests;

// At most Journeys:MaxParallel journeys at once. On BrowserStack never more than its sessions. [ParallelLimiter<T>] on
// JourneyTest replaces the library's [BrowserStackSessionLimit], so this limit has both. TUnit keys its semaphore by
// this type and reads Limit once, when it creates the semaphore.
public sealed class JourneyLimit : IParallelLimit
{
    public int Limit => UiAutomationSession.LoadedSettings is { } settings ? Of(settings) : 1;

    internal static int Of(UiAutomationSettings settings)
    {
        var journeys = Math.Max(1, settings.Bind<JourneySettings>(JourneySettings.Section).MaxParallel);
        return settings.Browser.Provider == BrowserProviderKind.BrowserStack
            ? Math.Min(journeys, Math.Max(1, settings.BrowserStack.MaxParallelSessions))
            : journeys;
    }
}
