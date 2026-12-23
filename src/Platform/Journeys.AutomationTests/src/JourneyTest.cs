using System.Runtime.ExceptionServices;
using _42.Platform.Automation.Shared.Steps;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation.Runtime.TUnit;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.Journeys.AutomationTests;

// The base class of a journey: a page of the admin UI signed in as a pool user, sform against the same deployment, and an
// HTTP client of its API. The step classes act; the journey narrates its case with Step(n, "…").
//   - Each member is made at its first use, so a journey that needs no sform starts none and makes no working directory.
//   - The user is the one of [UserRole(Role.X)] on the journey or its class (PlatformRoles.RequirementOf); any pool user
//     without one.
//   - Without Target:BaseUrl, the committed default, every journey is skipped, so dotnet test --solution 42.mono.slnx
//     passes without a platform.
// The category and the limiter apply to every derived class: a check makes sure that every journey derives from it
// (JourneyClassTests). TUnit creates an instance per attempt, so everything here belongs to one attempt.
[Category(JourneyCategories.Journey)]
[ParallelLimiter<JourneyLimit>]
public abstract class JourneyTest : UiTest
{
    private PlatformTarget? target;
    private string? apiBaseUrl;
    private App? app;
    private PlatformData? platformData;
    private SformSession? sform;
    private HttpClient? api;
    private OrganizationSteps? organization;

    // Settings.Bind<PlatformTarget>(PlatformTarget.Section): the admin UI and the organization it works in.
    protected PlatformTarget Target => target ??= Settings.Bind<PlatformTarget>(PlatformTarget.Section);

    // Target:ApiBaseUrl: the API of the admin UI, with /api.
    protected string ApiBaseUrl => apiBaseUrl ??= Settings.Bind<JourneyTarget>(PlatformTarget.Section).ApiBaseUrl;

    // The app shell of the admin UI, as PlatformTest makes it.
    protected App App => app ??= new App(Page, Target.MockScenario, Target.ApiTimeoutMs, Target.ApiWriteTimeoutMs, Scope.AddSecret);

    // The generated data, as PlatformTest makes it: names with the prefix at-<run id>, each named in the placeholders.
    protected PlatformData PlatformData => platformData ??= new PlatformData(Data, Session.RunId, Target.EmailDomain, Placeholders);

    // The runs of sform as machines against ApiBaseUrl, in a working directory named <Class>.<Method>; ended in CleanUpAsync,
    // after the journey's own clean-up (CleanUpJourneyAsync).
    protected SformSession Sform => sform ??= new SformSession(
        Scope,
        ApiBaseUrl,
        $"{GetType().Name}.{TestContext.Current?.Metadata.TestDetails.MethodName ?? "journey"}",
        TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);

    // An HTTP client of the API (Scope.CreateHttpClient): each call is an observation of the output model.
    protected HttpClient Api => api ??= Scope.CreateHttpClient(new Uri(ApiBaseUrl));

    // The disposable project of a journey, created in the admin UI's organization overview.
    protected OrganizationSteps Organization => organization ??= new OrganizationSteps(Scope, Target, new OverviewProjectCreator(App, AppRoutes.For(Target)));

    // The user of [UserRole(Role.X)]: PlatformRoles.RequirementOf(role).
    protected override UserRequirement RequiredUser => PlatformRoles.RequirementOf(UserRoleAttribute.Of(GetType(), TestContext.Current?.Metadata.TestDetails.MethodName));

    // The journey's own clean-up, such as the deletion of a machine it created; it runs also after a failure, before Sform
    // ends. Its exception fails an attempt that passed, as an exception of CleanUpAsync does.
    protected virtual Task CleanUpJourneyAsync()
    {
        return Task.CompletedTask;
    }

    // Runs CleanUpJourneyAsync, then ends Sform: its homes go, and its working directory too when the attempt passed and
    // the journey's clean-up did (as CliTest decides). Each part runs also when one before it failed; at the end the
    // failure is thrown again, or all of them as an AggregateException with the journey's own first, so the cause of a
    // machine that was not deleted is always in the report. Sealed, so no journey can end Sform before its own clean-up
    // has run.
    protected sealed override async Task CleanUpAsync()
    {
        var failures = new List<Exception>();
        try
        {
            await CleanUpJourneyAsync();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        if (sform is not null)
        {
            try
            {
                await sform.CleanUpAsync(failures.Count == 0 && TestContext.Current?.Execution.Result?.State is TestState.Passed);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        try
        {
            await base.CleanUpAsync();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Throw(failures[0]);
        }

        if (failures.Count > 1)
        {
            throw new AggregateException("The clean-up of the journey failed more than once.", failures);
        }
    }
}
