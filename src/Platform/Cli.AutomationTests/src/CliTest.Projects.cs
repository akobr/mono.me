using _42.Platform.Automation.Shared.Steps;
using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.Cli.Automation.Running.Terminal;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Cli.AutomationTests;

// A project of the test's own for a case that changes project-wide state (mode P, [DisposableProject]; the catalogue's P
// cases are Owner cases: the leased Owner creates the project and acts as its Owner), or an organization of its own for a
// case that deletes one. sform creates a project only through sform account points create, which asks for the
// organization and the name and has no options for them (it ends with 43 on redirected input), so it runs in a pseudo
// terminal: the organization is picked by typing its name into the selection (Sharprompt filters the list), or "Create
// new" and its name typed, then the project's name typed.
//
// The test deletes what it created and asks for its purge when it ends (DeleteDisposableTargetAtCleanup: sform account
// points delete <key> -y --purge-now, or account points purge <key> -y for a target the case left deleted). Both need a
// sign-in within the API's step-up window: a cleanup that the API refuses with StepUpRequired (the user's sign-in of the
// run is older than that) is logged and left to the maintenance purge (Maintenance/DisposableTargetMaintenance).
//
// A step "as the second user" of a P case runs as another pool user to whom the Owner granted a role in the project
// (AsGrantedUserAsync: lease, account id, account points grant). An organization role grants nothing in a project
// (access.md), so any pool user then holds exactly the granted role there, whatever its role in Target:Project; only the
// delete, the restore and the purge of a project are also for the Owners of its organization.
public abstract partial class CliTest
{
    // Creates "<Target:Organization>.<generated name>" as the leased user, who must be an Owner of the organization
    // ([UserRole(Role.Owner)]), through OrganizationSteps with sform account points create (SformProjectCreator), and
    // returns its key ("<org>.<project>"); its default view is "default". With actInIt (the default) the test acts in it
    // from then on (UseProject: ProjectKey, View, InProject and CreateMachineAsync name it); Target.ProjectKey stays the
    // target project (the <A> of a context case). points create sets the new project as the home's default, which is
    // removed again (SformHome.ResetDefaultProject), as every test starts without one; the editor of the home stays, so
    // a test of modes E and P may call UseEditorAsync before or after. The report's property disposableProject names the
    // key, and the models and outputs call the generated name <disposable-project>. The project is deleted and purged
    // when the test ends.
    protected async Task<string> CreateDisposableProjectAsync(bool actInIt = true)
    {
        var organization = new OrganizationSteps(Scope, Target, new SformProjectCreator(this));
        var project = await organization.CreateDisposableProjectAsync(CliData.ProjectName());
        DeleteDisposableTargetAtCleanup(project.Key);
        ownProjects.Add(project.Key);
        if (actInIt)
        {
            UseProject(project.Key);
        }

        return project.Key;
    }

    // Creates an organization of the test's own, "cli-<runId>-org-…", with as many projects as asked, as the leased user
    // through sform account points create in a pseudo terminal: "Create new" with the organization's name, the type
    // Commercial (an account has at most one personal organization; no answer is preselected, and Down picks the first)
    // and its first project, then the
    // organization picked for each further project. Any user may create an organization and becomes the Owner of it and
    // of its projects. Returns the organization's name and the keys of its projects ("<org>.<project>"),
    // whose roles the test may grant (GrantAsync). The default project that points create sets is removed again; the
    // organization, with every project in it, is deleted and purged when the test ends.
    protected async Task<(string Organization, IReadOnlyList<string> Projects)> CreateDisposableOrganizationAsync(int projects = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(projects, 1);

        var organization = CliData.OrganizationName();
        var first = CliData.ProjectName();
        await using (var terminal = await StartSformInTerminal(new SformRunOptions { Label = $"create the disposable organization {organization}" }, "account", "points", "create"))
        {
            await terminal.ExpectAsync("Select existing organization or create new");
            await terminal.SendAsync("Create new");
            await terminal.ExpectAsync("Create new");
            await terminal.SendKeyAsync(TerminalKey.Enter);
            await terminal.ExpectAsync("Name of your organization");
            await terminal.SendLineAsync(organization);
            await terminal.ExpectAsync("Is your organization personal or commercial?");
            await terminal.ExpectAsync("Commercial (");
            await terminal.SendKeyAsync(TerminalKey.Down);
            await terminal.SendKeyAsync(TerminalKey.Enter);
            await terminal.ExpectAsync("Name of your new project");
            await terminal.SendLineAsync(first);
            (await terminal.WaitForExitAsync()).ShouldSucceed();
        }

        DeleteDisposableTargetAtCleanup(organization);
        Scope.Properties["disposableOrganization"] = organization;

        var creator = new SformProjectCreator(this);
        var keys = new List<string> { $"{organization}.{first}" };
        while (keys.Count < projects)
        {
            var name = CliData.ProjectName();
            await creator.CreateProjectAsync(organization, name, CancellationToken.None);
            keys.Add($"{organization}.{name}");
        }

        Home.ResetDefaultProject();
        foreach (var key in keys)
        {
            ownProjects.Add(key);
        }

        return (organization, keys);
    }

    // The project or the organization (a key without a dot) is deleted and purged when the test ends, as the leased user
    // in Home: for a target the test created another way, e.g. the project of ACC-PNT-04's own account points create.
    protected void DeleteDisposableTargetAtCleanup(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        OnCleanUp(() => DeleteDisposableTargetAsync(key));
    }

    // The account id of the leased user ("Account ID: #<id>" of sform account), as account points grant takes it.
    protected async Task<string> AccountIdAsync()
    {
        return AccountOutput.AccountIdOf(await Sform(new SformRunOptions { Label = "the account id" }, "account"));
    }

    // Grants the role ("Reader", "Contributor", "ContributorWithSecrets", "Administrator", "Owner"; PlatformRoles) to the
    // account in a project of the test's own (the acting project by default), as the leased user:
    // sform account points grant <id> -p <project> -r <role>, which must succeed. Refused for any other project, where
    // the pool users' roles are fixed (a grant only raises a role, and nothing lowers it again).
    protected async Task GrantAsync(string accountId, string role, string? projectKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var project = projectKey ?? ProjectKey;
        if (!ownProjects.Contains(project))
        {
            throw new InvalidOperationException(
                $"The test grants roles only in a project of its own (CreateDisposableProjectAsync), not in {project}: the roles of the pool users in the target's projects are fixed.");
        }

        (await Sform(new SformRunOptions { Label = $"grant {role} to {accountId}" }, "account", "points", "grant", accountId, "-p", project, "-r", role))
            .ShouldSucceed();
    }

    // Another pool user of the test (any by default, or one of the requirement) to whom the leased user granted the role
    // in a project of the test's own (the acting project by default): the "second user" of a P case, e.g. a
    // ContributorWithSecrets who is refused -m (MCH-LIF-10) or an Administrator who cannot grant Owner (ACC-PNT-07). Its
    // AccountId is known; its runs (SformActor.Sform, CreateMachineAsync with MachineCreation.As) use its own home.
    protected async Task<SformActor> AsGrantedUserAsync(string role, UserRequirement? requirement = null, string? projectKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var other = await AsAnotherUserAsync(requirement ?? UserRequirement.Any);
        var accountId = await other.AccountIdAsync();
        await GrantAsync(accountId, role, projectKey);
        return other;
    }

    // Whether sform ended because the API asks for a newer sign-in (44 and the error code StepUpRequired): a delete, a
    // restore or a purge after the step-up window of the user's sign-in.
    protected static bool IsStepUpRequired(SformResult result)
    {
        return DisposableTargetCleanup.IsStepUpRequired(result);
    }

    // The cleanup of a disposable project or organization, not recorded: deleted with its purge asked for, or purged when
    // the case left it deleted; done when it is gone or purged already (DisposableTargetCleanup decides by sform's
    // output). A refusal for an old sign-in (StepUpRequired) is logged and left to the maintenance purge; any other failure
    // fails the attempt, as a machine the cleanup cannot delete does.
    private async Task DeleteDisposableTargetAsync(string key)
    {
        var kind = key.Contains('.', StringComparison.Ordinal) ? "project" : "organization";
        if (recentSignInAt is not null)
        {
            // a test that signed in for its changes renews that sign-in when it has grown old (a long wait for a purge)
            try
            {
                await EnsureRecentSignInAsync();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Session.Logger.LogWarning(exception, "{Test}: the cleanup could not renew the sign-in before it deletes the disposable {Kind} {Key}.", TestContext.Current?.Metadata.TestDetails.MethodName ?? GetType().Name, kind, key);
            }
        }

        var deleting = new SformRunOptions { Label = $"cleanup: delete and purge the disposable {kind} {key}" };
        var delete = await UnrecordedAsync(() => Sform(deleting, "account", "points", "delete", key, "-y", "--purge-now"));
        switch (DisposableTargetCleanup.AfterDelete(delete, key))
        {
            case CleanupStep.Done:
                return;
            case CleanupStep.LeaveToMaintenance:
                LeaveToMaintenance(kind, key);
                return;
            case CleanupStep.Fail:
                throw delete.Fail($"did not delete the disposable {kind} {key} the test created");
        }

        // the case left it deleted or purged it: its purge, which a purge requested already or done answers with 0 or 42
        var purging = new SformRunOptions { Label = $"cleanup: purge the deleted disposable {kind} {key}" };
        var purge = await UnrecordedAsync(() => Sform(purging, "account", "points", "purge", key, "-y"));
        switch (DisposableTargetCleanup.AfterPurge(purge))
        {
            case CleanupStep.Done:
                return;
            case CleanupStep.LeaveToMaintenance:
                LeaveToMaintenance(kind, key);
                return;
            default:
                throw purge.Fail($"did not purge the deleted disposable {kind} {key} the test created");
        }
    }

    private void LeaveToMaintenance(string kind, string key)
    {
        Session.Logger.LogWarning(
            "{Test}: the cleanup could not delete and purge the disposable {Kind} {Key}: the API asks for a newer sign-in (StepUpRequired). The maintenance purge removes it later (docs/Platform/Cli.AutomationTests/automation-tests.md#the-maintenance-purge).",
            TestContext.Current?.Metadata.TestDetails.MethodName ?? GetType().Name,
            kind,
            key);
    }

    // sform account points create in the test's pseudo terminal, as the leased user in the test's home: the organization
    // is picked by typing its name into the selection, the name typed. The run is the test's, so it is attached and
    // recorded with the test's other runs. Then the home's default project is removed again.
    private sealed class SformProjectCreator(CliTest test) : IProjectCreator
    {
        public async Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(organization);
            ArgumentException.ThrowIfNullOrWhiteSpace(project);
            cancellationToken.ThrowIfCancellationRequested();

            await using var terminal = await test.StartSformInTerminal(new SformRunOptions { Label = $"create the disposable project {project}" }, "account", "points", "create");
            await terminal.ExpectAsync("Select existing organization or create new");
            await terminal.SendAsync(organization);
            await terminal.ExpectAsync(organization);
            await terminal.SendKeyAsync(TerminalKey.Enter);
            await terminal.ExpectAsync("Name of your new project");
            await terminal.SendLineAsync(project);
            (await terminal.WaitForExitAsync()).ShouldSucceed();

            test.Home.ResetDefaultProject();
        }
    }
}
