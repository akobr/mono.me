using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Support;

namespace _42.Platform.UI.Admin.AutomationTests;

// The Settings section's helpers: a page load that shows a change of a project policy, secrets or machine
// authentication (the API reads both as they are stored, but a deployed one from before 424-480 caches the machine
// authentication per instance for up to a minute, so a reload served by another instance can show the policy before the
// change), and the message of a refusal that the mock words differently.
public abstract partial class PlatformTest
{
    // How long a deployed API from before 424-480 may serve a policy from an instance's cache, with a margin.
    private static readonly TimeSpan PolicyCacheTime = TimeSpan.FromSeconds(75);

    // Opens the page (open) and checks that it shows a saved project policy, secrets or machine authentication
    // (expectation, with the usual Expect timeouts). On the mock that is it; on a deployed target a failed attempt (an
    // instance with the old policy answered) opens the page again until PolicyCacheTime is over (Eventually), and the
    // last failure is the test's.
    protected async Task OpenUntilPolicyShowsAsync(Func<Task> open, Func<Task> expectation)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(expectation);

        await new Eventually(Target.IsMock ? TimeSpan.Zero : PolicyCacheTime, null).UntilAsync(async _ =>
        {
            await open();
            await expectation();
        });
    }

    // The exact message of a refusal on this target: the mock's, or a deployed API's, which the page may follow with
    // the API's hint.
    protected Regex TargetMessage(string mock, string live)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mock);
        ArgumentException.ThrowIfNullOrWhiteSpace(live);

        return Target.IsMock
            ? new Regex($"^{Regex.Escape(mock)}$")
            : new Regex($"^{Regex.Escape(live)}(?: .+)?$");
    }
}
