using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Platform.Cli.AutomationTests.Tests.Account;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Cli.AutomationTests.Maintenance;

// Housekeeping of the target, not a case of the catalogue (no [TestCase], outside Tests/, so no reporter gets its result
// and the catalogue check asks no row for it): the disposable projects and organizations that earlier runs left behind,
// mostly because their cleanup met the step-up (a sign-in older than the API's window, StepUpRequired). Skipped unless a
// run asks for it with Maintenance:Purge=true ([Maintenance]). [Serial]: it runs after the tests without a parallel
// constraint, so it competes with none of them for the pool's Owners; only targets of runs older than
// Maintenance:OlderThanHours (by the run id in their names, never the current run) are touched.
//
// A disposable project or organization belongs to the Owner who created it, and only its Owners see it in their account,
// so it works as every Owner of the pool in turn (the leased one, then each other one), each signed in afresh into an
// empty home with the password on the AuthKit page, as a delete and a purge need a recent sign-in:
//  1. account points: the projects of Target:Organization named like a disposable project (cli-<yyyyMMdd>-<HHmmss>-<xxxx>
//     -prj-…) and the organizations named like a disposable one (…-org-…) are deleted with account points delete <key> -y
//     --purge-now (an organization with its projects);
//  2. account points deleted: those named so and still pending without a purge request are purged with account points
//     purge <key> -y;
//  3. no delete or purge starts after Maintenance:BudgetSeconds; what it deleted, purged and left goes to
//     maintenance.txt and the session's log.
// It fails when sform refuses a delete or a purge for another reason than a target that is gone.
public sealed partial class DisposableTargetMaintenance : CliTest
{
    private readonly List<string> report = [];
    private readonly List<string> failures = [];
    private readonly Stopwatch clock = new();

    private MaintenanceSettings Maintenance => Settings.Bind<MaintenanceSettings>(MaintenanceSettings.Section);

    // No request starts after Maintenance:BudgetSeconds.
    private bool InBudget => clock.Elapsed < TimeSpan.FromSeconds(Maintenance.BudgetSeconds);

    [Test]
    [Maintenance]
    [Serial]
    [FreshSignIn]
    [UserRole(Role.Owner)]
    public async Task PurgeDisposableTargets()
    {
        clock.Start();
        var cutoff = DateTime.Now.AddHours(-Maintenance.OlderThanHours);

        await SignInRecentlyAsync();
        await CleanAsAsync(User.ToString(), Home, cutoff);

        var others = Session.Users.Users.Count(IsPlainOwner) - 1;
        for (var index = 0; index < others && InBudget; index++)
        {
            var other = await AsAnotherUserAsync(UserRequirement.WithRole(PlatformRoles.Owner));
            var home = FreshHome();
            await SignInAsync(other.User, home, new DeviceCodeOptions { UseCachedBrowserSession = false });
            await CleanAsAsync(other.User.ToString(), home, cutoff);
        }

        var summary = report.Count == 0 ? "Nothing to delete or purge." : string.Join('\n', report);
        await Scope.AttachTextAsync("maintenance.txt", summary + "\n", ArtifactKind.Other);
        Session.Logger.LogInformation("The maintenance purge of disposable targets:\n{Summary}", summary);

        if (failures.Count > 0)
        {
            Assert.Fail($"{failures.Count} delete(s) or purge(s) failed:\n  {string.Join("\n  ", failures)}");
        }
    }

    // A pool user who is an Owner of Target:Organization and stands for no feature.
    private static bool IsPlainOwner(TestUser user)
    {
        return user.HasRole(PlatformRoles.Owner) && !CliFeatures.OfUsers.Any(user.HasRole);
    }

    private async Task CleanAsAsync(string owner, SformHome home, DateTime cutoff)
    {
        var points = (await Sform(new SformRunOptions { Home = home, Label = $"the access points of {owner}" }, "account", "points")).ShouldSucceed();
        foreach (var key in AccessPointOutput.EntriesOf(points).Keys.Where(key => IsOldDisposable(key, cutoff)).Order(StringComparer.Ordinal))
        {
            if (!InBudget)
            {
                report.Add($"left (budget): {key}");
                continue;
            }

            var delete = await Sform(new SformRunOptions { Home = home, Label = $"maintenance: delete and purge {key}" }, "account", "points", "delete", key, "-y", "--purge-now");
            Record(owner, "deleted with a purge request", key, delete);
        }

        var deleted = (await Sform(new SformRunOptions { Home = home, Label = $"the deletions of {owner}" }, "account", "points", "deleted")).ShouldSucceed();
        foreach (var line in deleted.Lines)
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || !IsOldDisposable(words[0], cutoff) || !words.Contains("pending") || line.Contains("now, requested", StringComparison.Ordinal))
            {
                continue;
            }

            if (!InBudget)
            {
                report.Add($"left (budget): {words[0]}");
                continue;
            }

            var purge = await Sform(new SformRunOptions { Home = home, Label = $"maintenance: purge {words[0]}" }, "account", "points", "purge", words[0], "-y");
            Record(owner, "purge requested", words[0], purge);
        }
    }

    private void Record(string owner, string done, string key, SformResult result)
    {
        if (result.ExitCode is (int)CliExit.Success or (int)CliExit.NoWorkNeeded
            || (result.ExitCode == (int)CliExit.WrongInput && result.PlainStdOut.Contains("doesn't exist", StringComparison.Ordinal)))
        {
            report.Add($"{done}: {key} (as {owner})");
            return;
        }

        var reason = result.Lines.FirstOrDefault(line => line.StartsWith('!'))?.Trim() ?? $"exit {SformResult.Describe(result.ExitCode)}";
        report.Add($"failed: {key} (as {owner}): {reason}");
        failures.Add($"{key} (as {owner}): {reason}");
    }

    // A key of a disposable project of Target:Organization or a disposable organization, of a run older than the cutoff
    // and not the current run: "<Target:Organization>.cli-<stamp>-<id>-prj-…" or "cli-<stamp>-<id>-org-…" (CliData).
    private bool IsOldDisposable(string key, DateTime cutoff)
    {
        var dot = key.IndexOf('.', StringComparison.Ordinal);
        var (name, kind) = dot < 0
            ? (key, "org")
            : string.Equals(key[..dot], Target.Organization, StringComparison.Ordinal) ? (key[(dot + 1)..], "prj") : (string.Empty, string.Empty);

        if (DisposableName().Match(name) is not { Success: true } match
            || match.Groups["kind"].Value != kind
            || string.Equals(match.Groups["run"].Value, CliData.RunId, StringComparison.Ordinal))
        {
            return false;
        }

        return DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
            && started < cutoff;
    }

    // cli-<runId>-prj-… or cli-<runId>-org-…, the run id "<yyyyMMdd>-<HHmmss>-<xxxx>" (the session's local time).
    [GeneratedRegex(@"^cli-(?<run>(?<stamp>\d{8}-\d{6})-[a-z0-9]+)-(?<kind>prj|org)-", RegexOptions.CultureInvariant)]
    private static partial Regex DisposableName();
}
