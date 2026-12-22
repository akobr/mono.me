using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.Journeys.AutomationTests;
using _42.Platform.UI.Admin.Automation.Access;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Repository;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

// The library's session hooks find the setup here; the receivers report every result and retry per Execution:Retries.
// No [assembly: BrowserStackSessionLimit]: the limiter of the journeys (JourneyLimit, on JourneyTest) would replace it,
// so it has the sessions of BrowserStack itself.
[assembly: UiAutomationSetup<JourneyAutomationSetup>]
[assembly: ReportResults]
[assembly: ConfiguredRetry]

namespace _42.Platform.Journeys.AutomationTests;

// What the journeys add to the UI automation runtime: the AuthKit sign-in of the admin UI, the case files of repository
// mode as their only case system (docs/Platform/Journeys.AutomationTests/cases, copied to cases/ of the output), the checks
// of their settings (the admin UI's Target keys, Target:ApiBaseUrl, Journeys, Cli and the pool), the names of the target
// as placeholders of every journey, and the check of the target before the first journey: the admin UI as the admin suite
// checks it, then the API of Target:ApiBaseUrl.
public sealed class JourneyAutomationSetup : IUiAutomationSetup
{
    public string ReadmeHint => "docs/Platform/Journeys.AutomationTests/automation-tests.md";

    public IReadOnlyList<ISignInFlow> SignInFlows { get; } = [new AuthKitSignIn()];

    public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [RepositoryProvider.Instance];

    // The target's organization, project and view: <organization>, <project> and <view> of every journey.
    public IReadOnlyDictionary<string, string> TargetPlaceholders(UiAutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Bind<PlatformTarget>(PlatformTarget.Section).Placeholders();
    }

    public void Validate(UiAutomationSettings settings, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(errors);

        // The keys of the admin UI first, as the admin suite checks them, then the journeys' own.
        var target = settings.Bind<PlatformTarget>(PlatformTarget.Section);
        target.ValidateAdminUi(errors);

        if (settings.Users.Pool.Count == 0)
        {
            errors.Add("Users:Pool is empty; add the pre-provisioned users to testsettings.local.json and their passwords to the user secrets (docs/Platform/Journeys.AutomationTests/automation-tests.md, \"Configure\").");
        }

        // The address sform takes as a machine's STORYTELLER_ENDPOINT, so a journey does not fail at its first run of
        // sform, after it has made a project and a machine.
        var api = settings.Bind<JourneyTarget>(PlatformTarget.Section).ApiBaseUrl;
        if (!IsTakenBySform(api))
        {
            errors.Add($"Target:ApiBaseUrl '{WithoutUserInfo(api)}' is not the address of the Storyteller API: an absolute https URL, or http on localhost or a loopback address such as 127.0.0.1, with /api and without user info, a query or a fragment, e.g. http://127.0.0.1:7071/api.");
        }

        if (target.IsMock)
        {
            errors.Add("The journeys need a real API: the mock of the admin UI has its API inside the browser, where sform cannot reach it. Remove Target:MockScenario and set Target:SignIn to AuthKit.");
        }

        var journeys = settings.Bind<JourneySettings>(JourneySettings.Section);
        if (journeys.MaxParallel < 1)
        {
            errors.Add($"Journeys:MaxParallel {journeys.MaxParallel} is not positive; it is how many journeys run at once, e.g. 1.");
        }

        var cli = settings.Bind<CliSettings>(CliSettings.Section);
        if (cli.TimeoutMs < 1_000)
        {
            errors.Add($"Cli:TimeoutMs {cli.TimeoutMs} is less than 1000; it is how long one run of sform may take, e.g. 120000.");
        }

        if (SformLocator.Check(cli.Path) is { } missing)
        {
            errors.Add(missing);
        }
    }

    // Once per run, before the first journey, as a pool user; a failure fails every journey at once:
    //   1. the admin UI opens the organization, the project and the view (PlatformTargetCheck, as in the admin suite);
    //   2. GET v1/auth/configuration below Target:ApiBaseUrl, which is anonymous, answers the API's auth configuration
    //      within Target:ApiTimeoutMs (AnswerOfApiAsync).
    public async Task CheckTargetAsync(TargetCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var target = context.Settings.Bind<PlatformTarget>(PlatformTarget.Section);
        await new PlatformTargetCheck(context.Page, target, context.User).RunAsync();

        var api = context.Settings.Bind<JourneyTarget>(PlatformTarget.Section).ApiBaseUrl;
        if (await AnswerOfApiAsync(context.Scope.CreateHttpClient(new Uri(api)), target.ApiTimeoutMs, cancellationToken) is { } gave)
        {
            throw new TargetCheckException(
                $"Target:ApiBaseUrl '{api}' does not answer as the Storyteller API: GET v1/auth/configuration gave {gave}. Set it to the Storyteller API that the admin UI at Target:BaseUrl calls, with /api, e.g. http://127.0.0.1:7071/api.");
        }
    }

    // Null when GET v1/auth/configuration answered within timeoutMs as the API does: 200 with a JSON object that has a
    // string Provider. Else the status, the content type or the error, for the message. A 200 alone is not enough: the
    // dev server of the admin UI answers every path with its index.html and 200, also the admin UI's address with /api.
    // client: one whose base address is Target:ApiBaseUrl with a '/' at its end (TestScope.CreateHttpClient adds it).
    internal static async Task<string?> AnswerOfApiAsync(HttpClient client, int timeoutMs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);
        try
        {
            using var response = await client.GetAsync("v1/auth/configuration", timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return $"{(int)response.StatusCode} ({response.ReasonPhrase ?? response.StatusCode.ToString()})";
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                return $"200 with {mediaType ?? "no content type"}, not the API's auth configuration";
            }

            return IsAuthConfiguration(await response.Content.ReadAsStringAsync(timeout.Token))
                ? null
                : "200 with JSON that is not the API's auth configuration (an object with a string Provider)";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return $"no answer within {timeoutMs} ms (Target:ApiTimeoutMs)";
        }
        catch (HttpRequestException exception)
        {
            return $"the error {exception.Message}";
        }
    }

    // sform's rule for the API base of a machine (StorytellerUrlRule.RequireEndpoint of the SDK, its cases in the CLI's
    // MachineSignInSettingsTests): an absolute https URL, or http to localhost as written or to a loopback address
    // literal, never to a name that DNS resolves (such as "loopback", which Uri reports as localhost); no user info, and
    // no query or fragment, as paths are appended to it.
    private static bool IsTakenBySform(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0)
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp
                && uri.IsLoopback
                && (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || string.Equals(WrittenHost(uri), "localhost", StringComparison.OrdinalIgnoreCase)));
    }

    // The host as written in the address, without its port.
    private static string WrittenHost(Uri uri)
    {
        var text = uri.OriginalString;
        var start = text.IndexOf("://", StringComparison.Ordinal) + 3;
        var end = text.IndexOfAny(['/', '?', '#', '\\'], start);
        var authority = end < 0 ? text[start..] : text[start..end];
        authority = authority[(authority.LastIndexOf('@') + 1)..];
        var port = authority.LastIndexOf(':');
        return port < 0 ? authority : authority[..port];
    }

    // The address for a message: its user info, which can hold a password, as ***.
    private static string WithoutUserInfo(string value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0
            ? $"{uri.Scheme}://***@{uri.GetComponents(UriComponents.Host | UriComponents.Port | UriComponents.PathAndQuery | UriComponents.Fragment, UriFormat.UriEscaped)}"
            : value;
    }

    // The API's answer names its identity provider, e.g. {"Provider":"AuthKit","ClientId":"client_…",…}.
    private static bool IsAuthConfiguration(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject answer
                && answer["Provider"] is JsonValue provider
                && provider.GetValueKind() == JsonValueKind.String;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
