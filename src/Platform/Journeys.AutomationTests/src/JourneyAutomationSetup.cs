using System.Net;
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

        // sform takes http for a machine on a loopback address only.
        var api = settings.Bind<JourneyTarget>(PlatformTarget.Section).ApiBaseUrl;
        if (!Uri.TryCreate(api, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            errors.Add($"Target:ApiBaseUrl '{api}' is not the address of the Storyteller API: an absolute https URL, or http on localhost or 127.0.0.1, with /api, e.g. http://127.0.0.1:7071/api.");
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
    //   2. GET v1/auth/configuration below Target:ApiBaseUrl, which is anonymous, answers 200 within Target:ApiTimeoutMs.
    public async Task CheckTargetAsync(TargetCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var target = context.Settings.Bind<PlatformTarget>(PlatformTarget.Section);
        await new PlatformTargetCheck(context.Page, target, context.User).RunAsync();

        var api = context.Settings.Bind<JourneyTarget>(PlatformTarget.Section).ApiBaseUrl;
        if (await AnswerOfApiAsync(context.Scope, api, target.ApiTimeoutMs, cancellationToken) is { } gave)
        {
            throw new TargetCheckException(
                $"Target:ApiBaseUrl '{api}' does not answer as the Storyteller API: GET v1/auth/configuration gave {gave}. Set it to the API of the admin UI at Target:BaseUrl, with /api.");
        }
    }

    // Null when GET v1/auth/configuration answered 200 within timeoutMs; else the status or the error, for the message.
    private static async Task<string?> AnswerOfApiAsync(TestScope scope, string api, int timeoutMs, CancellationToken cancellationToken)
    {
        var client = scope.CreateHttpClient(new Uri(api));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);
        try
        {
            using var response = await client.GetAsync("v1/auth/configuration", timeout.Token);
            return response.StatusCode == HttpStatusCode.OK
                ? null
                : $"{(int)response.StatusCode} ({response.ReasonPhrase ?? response.StatusCode.ToString()})";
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
}
