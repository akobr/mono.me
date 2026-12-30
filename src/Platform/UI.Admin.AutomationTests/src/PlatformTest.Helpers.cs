using System.Text.Json;
using _42.Platform.Automation.Shared.Steps;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using Microsoft.Playwright;

namespace _42.Platform.UI.Admin.AutomationTests;

// The helpers of the tests: a disposable project for project-wide changes (a disposable organization, its deletion at
// the end and a fresh sign-in are in PlatformTest.ORG.cs), the recorders of what the page copies and fetches (init
// scripts: install them before the first navigation), downloads, the mock API and a second page.
public abstract partial class PlatformTest
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private MockApi? mockApi;

    // The API of the mock build, in the view of Routes (another view: new MockApi(App, routes)); only on a mock target
    // (Target.IsMock), so a test that uses it is [MockOnly], or uses OpenSecondPageAsync on a deployed target.
    protected MockApi MockApi => Target.IsMock
        ? mockApi ??= new MockApi(App, Routes)
        : throw new InvalidOperationException(
            "MockApi works on the admin UI's mock build only (Target:MockScenario set or Target:SignIn None); mark the test [MockOnly(…)], or write through a second page (OpenSecondPageAsync) on a deployed target.");

    // A new project in Target:Organization for a test that changes project-wide state (mode P, [DisposableProject]):
    // OrganizationSteps with New project on the organization overview (OverviewProjectCreator) and a generated key
    // (PlatformData.ProjectKey()), or project, the key of the test's model, where creating the project is a step of its
    // case; as an Owner of the organization ([UserRole(Role.Owner)]). Returns once the toast "Project <key> created" showed
    // and the project's annotations opened (the app's own landing), with the project's routes in its default view. On a
    // deployed target the project is deleted and purged when the test ends (CleanUpAsync; one that the API's step-up
    // refuses is left to the maintenance purge), also when its page did not open in time. The report's property
    // disposableProject names it as <organization>.<project>, and the models and outputs call it <disposable-project>, unless the test named its key before (<p2>).
    protected async Task<AppRoutes> CreateDisposableProjectAsync(string? description = null, string? project = null)
    {
        var routes = AppRoutes.For(Target);
        var organization = new OrganizationSteps(Scope, Target, new OverviewProjectCreator(App, routes, description));
        var key = project ?? PlatformData.ProjectKey();
        if (User.HasRole(PlatformRoles.Owner))
        {
            // before the create, so a project whose page fails to open goes too, and a key that is not of this run creates
            // nothing; a cleanup finds one never created gone
            DeleteDisposableTargetAtCleanup($"{Target.Organization}.{key}");
        }

        var created = await organization.CreateDisposableProjectAsync(key);
        return routes with { Organization = created.Organization, Project = created.Project, View = AppRoutes.DefaultView };
    }

    // Records what the page copies (navigator.clipboard.writeText and write, document.execCommand('copy')) instead of
    // writing the system clipboard, on every engine and provider; read it with CopiedTextAsync or
    // WaitForCopiedTextAsync. Install it before the first navigation (an init script of the context, also in a second
    // page); in a page that loaded already it applies at once too.
    protected async Task InstallClipboardRecorderAsync()
    {
        await Context.AddInitScriptAsync(PageScripts.ClipboardRecorder);
        if (HasLoaded(Page))
        {
            await Page.EvaluateAsync(PageScripts.ClipboardRecorder);
        }
    }

    // The text the page copied last, null when it copied nothing (or the recorder is not installed).
    protected async Task<string?> CopiedTextAsync()
    {
        return await Page.EvaluateAsync<string?>("() => (window.__copied ?? []).at(-1) ?? null");
    }

    // Waits until the text the page copied last is the expected one (up to Execution:ActionTimeoutMs), e.g. after a
    // click on a Copy button. The error shows both texts, a copied secret only as *** once it is one of the test's
    // (Scope.AddSecret), as the credentials of a machine are.
    protected async Task WaitForCopiedTextAsync(string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        await Verify($"the page copied \"{expected}\"", () => PollCopiedTextAsync(expected));
    }

    // Records every fetch of the page (method, URL, body) for a check that a request was or was not sent; read with
    // RecordedRequestsAsync. Install it before the first navigation, like the clipboard recorder.
    protected async Task InstallRequestRecorderAsync()
    {
        await Context.AddInitScriptAsync(PageScripts.RequestRecorder);
        if (HasLoaded(Page))
        {
            await Page.EvaluateAsync(PageScripts.RequestRecorder);
        }
    }

    // The fetches of the page since its last load, oldest first (the record starts again with each page load).
    protected async Task<IReadOnlyList<RecordedRequest>> RecordedRequestsAsync()
    {
        var json = await Page.EvaluateAsync<string>("() => JSON.stringify(window.__requests ?? [])");
        return JsonSerializer.Deserialize<RecordedRequest[]>(json, WebJson) ?? [];
    }

    // Waits until the page sent a request whose path ends with pathEnd and whose query parameter matches the pattern (a
    // JavaScript regular expression), among the fetches the request recorder (InstallRequestRecorderAsync) holds since
    // the last page load, up to Execution:ActionTimeoutMs; the error tells what the page sent instead.
    protected async Task WaitForRequestAsync(string pathEnd, string parameter, string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathEnd);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameter);
        ArgumentNullException.ThrowIfNull(pattern);
        await Verify($"the page requested …{pathEnd} with {parameter} matching /{pattern}/", () => PollRequestAsync(pathEnd, parameter, pattern));
    }

    // Runs the action (e.g. the click on a download button) and returns the file it downloads, read over the browser's
    // connection (never Download.PathAsync, which a remote browser does not have), within timeoutMs. The file is not
    // kept as an artifact.
    protected Task<DownloadedFile> DownloadAsync(Func<Task> action, int timeoutMs = 60_000)
    {
        return DownloadAsync(action, _ => Task.CompletedTask, timeoutMs);
    }

    // Like DownloadAsync(action, timeoutMs), but runs started with the suggested file name as soon as the download
    // begins, before its bytes are read: a toast that confirms the download lasts about 5 seconds, and reading a large
    // file over a remote browser's connection can take longer.
    protected async Task<DownloadedFile> DownloadAsync(Func<Task> action, Func<string, Task> started, int timeoutMs = 60_000)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(started);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutMs, 1);

        var download = await Page.RunAndWaitForDownloadAsync(action, new() { Timeout = timeoutMs });
        await started(download.SuggestedFilename);
        await using var stream = await download.CreateReadStreamAsync()
            ?? throw new InvalidOperationException($"The download of {download.SuggestedFilename} has no content: {await download.FailureAsync()}");
        using var content = new MemoryStream();
        await stream.CopyToAsync(content);
        return new DownloadedFile(download.SuggestedFilename, content.ToArray());
    }

    // The downloaded file has the name, shown in the recording like the other checks of a file: wrap those in Verify where
    // the test makes them, e.g. Verify("the file holds …", () => KeyValueExportFiles.ExpectFlatValue(…)).
    protected Task ExpectFileNameAsync(DownloadedFile file, string name)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Verify($"the downloaded file is named \"{name}\"", async () => await Assert.That(file.SuggestedFilename).IsEqualTo(name));
    }

    protected Task ExpectFileNotEmptyAsync(DownloadedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Verify($"{file.SuggestedFilename} is not empty", async () => await Assert.That(file.Content.Length).IsGreaterThan(0));
    }

    // A second page in the test's context (the same sign-in, traced with it, closed at the end) with its own App, whose
    // first navigation carries the mock scenario: "another writer" of a deployed target that saves through the UI. On
    // the mock its tab has data of its own (MSW keeps it in sessionStorage), so a concurrent edit there uses MockApi.
    protected async Task<App> OpenSecondPageAsync()
    {
        var page = await Context.NewPageAsync();
        return App.Of(Scope, page, Target);
    }

    private static bool HasLoaded(IPage page)
    {
        return Uri.TryCreate(page.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https";
    }

    private async Task PollCopiedTextAsync(string expected)
    {
        try
        {
            await Page.WaitForFunctionAsync("expected => (window.__copied ?? []).at(-1) === expected", expected, new() { PollingInterval = 100 });
        }
        catch (TimeoutException exception)
        {
            var copied = await Page.EvaluateAsync<string[]?>("() => window.__copied ?? null");
            var what = copied is null
                ? "the clipboard recorder is not installed (InstallClipboardRecorderAsync before the first navigation)"
                : copied.Length == 0 ? "the page copied nothing"
                : $"the page copied {string.Join(", ", copied.Select(text => $"'{text}'"))}";
            throw new TimeoutException($"The page did not copy '{expected}': {what}.", exception);
        }
    }

    private async Task PollRequestAsync(string pathEnd, string parameter, string pattern)
    {
        try
        {
            await Page.WaitForFunctionAsync(
                """
                ([pathEnd, parameter, pattern]) => (window.__requests ?? []).some((request) => {
                  const url = new URL(request.url);
                  return url.pathname.endsWith(pathEnd) && new RegExp(pattern).test(url.searchParams.get(parameter) ?? '');
                })
                """,
                new[] { pathEnd, parameter, pattern },
                new() { PollingInterval = 100 });
        }
        catch (TimeoutException exception)
        {
            var installed = await Page.EvaluateAsync<bool>("() => Array.isArray(window.__requests)");
            IReadOnlyList<RecordedRequest> requests = installed ? await RecordedRequestsAsync() : [];
            var what = !installed
                ? "the request recorder is not installed (InstallRequestRecorderAsync before the first navigation)"
                : requests.Count == 0 ? "the page sent nothing"
                : $"the page sent {string.Join(", ", requests.Select(request => $"{request.Method} {request.Url}"))}";
            throw new TimeoutException($"The page did not request …{pathEnd} with {parameter} matching '{pattern}': {what}.", exception);
        }
    }
}
