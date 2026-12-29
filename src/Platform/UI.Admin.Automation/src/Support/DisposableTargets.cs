using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.Automation.Support;

// The deletion of a disposable project or organization through the Storyteller API (424-390), as its Owner: the delete
// with the key as the confirmation (DELETE v1/access/points/<key>?confirm=<key>), then the purge request ("Delete now",
// POST …/purge?confirm=<key>), which the API's worker carries out within minutes. Both are idempotent: a delete of a
// deleted target answers its deletion, a purge request of a purged or purging one answers it as it is. The test cleanup
// (PlatformTest.CleanUpAsync) and the maintenance purge (AutomationDataTests.PurgeDisposableTargets) decide what an
// outcome means for them. Not on the mock, whose data is gone with its page.
public static class DisposableTargets
{
    // Refuses a key that the run did not generate: the project of "<org>.<project>", or the organization, does not start
    // with the run's slug ("at-<runId>", PlatformData.RunSlug) and a '-'. A test may take the names of its disposable
    // targets from its JSON model, and a fixed name there could be a project that people use: its create fails, because the
    // project exists, and the cleanup would delete and purge it.
    public static void ThrowIfNotOfRun(string key, string runSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(runSlug);

        if (!key[(key.LastIndexOf('.') + 1)..].StartsWith($"{runSlug}-", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"'{key}' is no project or organization of this run ({runSlug}-…), so the cleanup must not delete it. Generate the name with PlatformData.ProjectKey() or PlatformData.OrganizationKey(); a JSON model takes it as a placeholder that the test sets.",
                nameof(key));
        }
    }

    // Deletes the target and asks for its purge; a refusal of the API that StorytellerApi throws (a 403, a 5xx, a second
    // 401) is thrown.
    public static async Task<DisposableTargetOutcome> DeleteAndPurgeAsync(StorytellerApi api, string key)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var point = $"access/points/{Uri.EscapeDataString(key)}";
        StorytellerApiResponse delete;
        try
        {
            delete = await api.SendAsync("DELETE", AppRoutes.WithQuery(point, ("confirm", key)));
        }
        catch (TimeoutException exception)
        {
            return new(DisposableTargetResult.NoAnswer, exception.Message);
        }

        switch (delete)
        {
            case { IsStepUpRequired: true }:
                return new(DisposableTargetResult.StepUpRequired, $"the delete needs a recent sign-in: {delete.Message()}");

            // Gone: never there, or purged and its name released; a project of a deleted organization goes with the
            // organization's purge.
            case { Status: 404 } when delete.ErrorCode() != "ProjectDeleted":
                return new(DisposableTargetResult.Gone, delete.Message());

            // A repeated delete answers the deletion as it is (the case deleted it already): its purge is asked for below,
            // unless it is purged already.
            case { IsSuccess: true } when StatusOf(delete) == "Purged":
                return new(DisposableTargetResult.Gone, "purged already");
            case { IsSuccess: true } or { Status: 404 }:
                break;
            default:
                return new(DisposableTargetResult.Refused, $"the delete answered {delete.Status} {delete.Message()}");
        }

        StorytellerApiResponse purge;
        try
        {
            purge = await api.SendAsync("POST", AppRoutes.WithQuery($"{point}/purge", ("confirm", key)));
        }
        catch (TimeoutException exception)
        {
            return new(DisposableTargetResult.NoAnswer, $"deleted; {exception.Message}");
        }

        return purge switch
        {
            { IsSuccess: true } => new(DisposableTargetResult.Purging, "deleted, its purge asked for"),
            { Status: 404 } => new(DisposableTargetResult.Gone, purge.Message()),
            { IsStepUpRequired: true } => new(DisposableTargetResult.StepUpRequired, $"deleted, but its purge needs a recent sign-in: {purge.Message()}"),
            _ => new(DisposableTargetResult.Refused, $"deleted, but the purge request answered {purge.Status} {purge.Message()}"),
        };
    }

    // The Status of an AccessPointDeletion ("Pending", "Purging", "Purged", …); null when the body has none.
    private static string? StatusOf(StorytellerApiResponse response)
    {
        try
        {
            return response.Json()?["Status"]?.ToString();
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
