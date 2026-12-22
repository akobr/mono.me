using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.TUnit;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.Cli.AutomationTests.Fixtures;

// One view of Target:Project with the annotations the query cases of story only read (QueryAnnotations), created once
// per run by an Editor who stands for no user feature: the cases of AnnotationQueryTests take it through their property
// Queries. Its runs of sform are attached in its own folder, <run>/Fixtures.AnnotationQueriesFixture/annotation-queries/
// (sform-<n>.txt, redacted); the data is kept, as every test's data is.
public sealed class AnnotationQueriesFixture : SharedFixture
{
    public const string SharedKey = "annotation-queries";

    private string? view;
    private QueryAnnotations? annotations;

    public string View => view ?? throw NotSetUp();

    public QueryAnnotations Annotations => annotations ?? throw NotSetUp();

    protected override UserRequirement RequiredUser => CliFeatures.WithoutFeatureUsers(PlatformRoles.Editing);

    // 1. The names of the view and the annotations, from a CliData over the scope's data and the run's id, without a
    //    PlaceholderMap: the tests register the names in their own scopes (AnnotationQueryTests.ReadQueries).
    // 2. A working directory, removed at the end, and a runner over the scope.
    // 3. The user's home of the run, signed in through the device code also when it is signed in already: sform account
    //    then checks the session, and signs in again when it is no longer valid.
    // 4. sform story set <key> -p <Target:Project> -v <view> for each key, ancestors first; each must succeed.
    protected override async Task SetUpAsync(TestScope scope, CancellationToken cancellationToken)
    {
        var session = scope.Session;
        var target = session.Settings.Bind<CliTarget>(PlatformTargetSettings.Section);
        var data = new CliData(scope.Data, session.RunId);
        var name = data.ViewName();
        var queries = QueryAnnotations.Create(data);

        var workingDirectory = SformHomes.NewWorkingDirectory(session, SharedKey);
        try
        {
            var runner = new SformRunner(SformRunnerOptions.For(scope, target.BaseUrl, workingDirectory, cancellationToken));
            var home = SformHomes.ForUser(session, scope.User);
            home.ResetDefaults();

            var signIn = await new DeviceCodeSignIn(runner, scope, target.AuthKitOrganizationId).SignInAsync(scope.User, home, cancellationToken: cancellationToken);
            if (!signIn.IsSignedIn)
            {
                throw signIn.Result.Fail("did not sign the pool user in");
            }

            foreach (var key in queries.Keys)
            {
                (await runner.RunAsync(["story", "set", key, "-p", target.ProjectKey, "-v", name], new SformRunOptions { Home = home })).ShouldSucceed();
            }
        }
        finally
        {
            SformHomes.RemoveDirectory(workingDirectory, session.FileSystem);
        }

        view = name;
        annotations = queries;
    }

    private InvalidOperationException NotSetUp()
    {
        return new InvalidOperationException($"The shared fixture '{Key}' ({nameof(AnnotationQueriesFixture)}) was not set up: it has no view yet.");
    }
}
