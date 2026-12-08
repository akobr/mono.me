using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Pages;
using _42.Platform.UI.Admin.AutomationTests.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Maintenance;

// The disposable projects and organizations of earlier runs (424-390). A test deletes and purges its disposable targets
// when it ends (PlatformTest.CleanUpAsync), but the API asks for a sign-in within its step-up window for a delete and a
// purge, and a pool user's session keeps the time of its first sign-in of the run: in a long run most cleanups are
// refused and leave their targets here. A disposable project belongs to the Owner who created it, but every Owner of the
// organization may delete it; a disposable organization only to its creator, any pool user (New organization is for
// everyone), whose account alone lists it.
public sealed partial class AutomationDataTests
{
    // PurgeDisposableTargets: deletes the disposable projects and organizations of earlier runs and asks for their purge.
    // Through the API (StorytellerApi), each user signed in afresh first (SignInRecentlyAsync):
    //  1. as the leased Owner of Target:Organization: the organization's deletion preview, which lists every project of it
    //     (members or not, deleted ones too), and the user's own organizations (GET v1/access/account) and open deletions
    //     (GET v1/access/deletions);
    //  2. as every other pool user in turn, in a context of its own: its organizations and open deletions;
    //  3. of these, the keys named like a disposable project of Target:Organization (at-<yyyyMMdd>-<HHmmss>-<xxxx>-prj-…)
    //     or a disposable organization (…-org-…) of another run older than Maintenance:OlderThanHours (by the run id in
    //     the name) are deleted with the key as the confirmation and their purge asked for (DisposableTargets: a deleted
    //     one answers its deletion, a purged one is gone), four at a time;
    //  4. starts no request or sign-in after Maintenance:BudgetSeconds and writes what it did to the test's output.
    // It fails when the API refuses a list, and when it refuses a delete or a purge for another reason than a recent
    // sign-in; a target without an answer in time, or one a busy pool user holds, is left for the next run.
    [Test]
    [Category(AutomationCategories.Maintenance)]
    [Serial]
    [RequiresPurge]
    [UserRole(Role.Owner)]
    public async Task PurgeDisposableTargets()
    {
        clock.Start();
        var routes = AppRoutes.For(Target);
        var cutoff = DateTime.Now.AddHours(-Maintenance.OlderThanHours);
        var failures = new List<string>();
        try
        {
            await SignInRecentlyAsync();
            var api = new StorytellerApi(App, routes, Context.APIRequest);
            await api.ConnectAsync();

            var keys = new SortedSet<string>(StringComparer.Ordinal);
            keys.UnionWith(await ProjectsOfAsync(api, routes.Organization));
            keys.UnionWith(await OwnTargetsAsync(api));
            await DeleteAndPurgeAsync(api, User, keys.Where(key => IsOldDisposable(key, cutoff)), failures);

            for (var others = Session.Users.Users.Count - 1; others > 0 && InBudget; others--)
            {
                TestUser other;
                try
                {
                    other = await LeaseAnotherUserAsync(UserRequirement.Any);
                }
                catch (UserLeaseException exception)
                {
                    notes.Add($"The organizations of {others} other pool user(s) are left for the next run: {exception.Message}");
                    break;
                }

                var context = await OpenBrowserAsync(other);
                var app = new App(await context.NewPageAsync(), null, Target.ApiTimeoutMs, Target.ApiWriteTimeoutMs);
                await SignInRecentlyAsync(app, other);
                var theirs = new StorytellerApi(app, routes, context.APIRequest);
                await theirs.ConnectAsync();
                await DeleteAndPurgeAsync(theirs, other, (await OwnTargetsAsync(theirs)).Where(key => IsOldDisposable(key, cutoff)), failures);
            }
        }
        finally
        {
            TestContext.Current?.Output.WriteLine(DisposableSummary(routes));
        }

        await Assert.That(failures).IsEmpty().Because($"the API refused to delete or purge:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", failures)}");
    }

    // "at-<run>-prj-…" or "at-<run>-org-…" (PlatformData.ProjectKey and OrganizationKey), the run id "<yyyyMMdd>-<HHmmss>-<xxxx>"
    // in the session's local time.
    [GeneratedRegex(@"^at-(?<run>(?<stamp>\d{8}-\d{6})-[a-z0-9]{4})-(?<kind>prj|org)-", RegexOptions.CultureInvariant)]
    private static partial Regex DisposableName();

    // Every project of the organization (its deletion preview, an Owner's read), as "<org>.<project>".
    private static async Task<IEnumerable<string>> ProjectsOfAsync(StorytellerApi api, string organization)
    {
        var response = await api.SendAsync("GET", $"access/points/{Uri.EscapeDataString(organization)}/deletion-preview");
        return response.IsSuccess
            ? Strings(response.Json()?["Projects"])
            : throw new HttpRequestException($"The API did not list the projects of {organization}: {response.Status} {response.Message()}", null, (HttpStatusCode)response.Status);
    }

    // The user's organizations (the keys of the account's AccessMap without a dot) and the keys of its open deletions.
    private static async Task<IEnumerable<string>> OwnTargetsAsync(StorytellerApi api)
    {
        var account = await api.SendAsync("GET", "access/account");
        var deletions = await api.SendAsync("GET", "access/deletions");
        foreach (var (what, response) in new[] { ("account", account), ("deletions", deletions) })
        {
            if (!response.IsSuccess)
            {
                throw new HttpRequestException($"The API did not answer the {what} of the user: {response.Status} {response.Message()}", null, (HttpStatusCode)response.Status);
            }
        }

        var organizations = (account.Json()?["AccessMap"]?.AsObject().Select(pair => pair.Key) ?? [])
            .Where(key => !key.Contains('.', StringComparison.Ordinal));
        var deleted = deletions.Json()?["Items"]?.AsArray().Select(item => item?["Key"]?.ToString()).OfType<string>() ?? [];
        return organizations.Concat(deleted);
    }

    private static IEnumerable<string> Strings(JsonNode? array)
    {
        return array?.AsArray().Select(item => item?.ToString()).OfType<string>() ?? [];
    }

    // A disposable project of Target:Organization or a disposable organization of a run older than the cutoff, and not
    // of this run.
    private bool IsOldDisposable(string key, DateTime cutoff)
    {
        var dot = key.IndexOf('.', StringComparison.Ordinal);
        var (name, kind) = dot < 0
            ? (key, "org")
            : string.Equals(key[..dot], Target.Organization, StringComparison.Ordinal) ? (key[(dot + 1)..], "prj") : (string.Empty, string.Empty);

        return DisposableName().Match(name) is { Success: true } match
            && match.Groups["kind"].Value == kind
            && !string.Equals(match.Groups["run"].Value, PlatformData.RunId, StringComparison.Ordinal)
            && DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
            && started < cutoff;
    }

    // Deletes and purges the keys as the user, Parallelism at a time, while the budget lasts.
    private async Task DeleteAndPurgeAsync(StorytellerApi api, TestUser user, IEnumerable<string> keys, List<string> failures)
    {
        await ForEachAsync(keys, async key =>
        {
            var outcome = await DisposableTargets.DeleteAndPurgeAsync(api, key);
            switch (outcome.Result)
            {
                case DisposableTargetResult.Purging:
                    purged.Enqueue($"{key} (as {user})");
                    break;
                case DisposableTargetResult.Gone:
                    deleted.Enqueue($"{key} (as {user}, gone already: {outcome.Detail})");
                    break;
                case DisposableTargetResult.NoAnswer:
                    left.Enqueue($"{key}: {outcome.Detail}");
                    break;
                default:
                    skipped.Enqueue($"{key} (as {user}): {outcome.Detail}");
                    lock (failures)
                    {
                        failures.Add($"{key} (as {user}): {outcome.Detail}");
                    }

                    break;
            }
        });
    }

    private string DisposableSummary(AppRoutes routes)
    {
        var maintenance = Maintenance;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"PurgeDisposableTargets of {routes.Organization} and the organizations of Users:Pool:");
        text.AppendLine(CultureInfo.InvariantCulture, $"the disposable projects and organizations of runs other than {PlatformData.RunSlug} older than {maintenance.OlderThanHours} h, within {maintenance.BudgetSeconds} s (took {clock.Elapsed.TotalSeconds:F0} s).");
        foreach (var note in notes)
        {
            text.AppendLine(note);
        }

        AppendKeys(text, "Deleted, their purge asked for", purged);
        AppendKeys(text, "Gone already", deleted);
        AppendKeys(text, "Refused", skipped);
        AppendKeys(text, "Left for the next run (the budget ran out, or no answer in time)", left);
        return text.ToString();
    }
}
