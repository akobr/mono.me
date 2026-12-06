using _42.Testing.UI.Automation.Runtime;

namespace _42.Platform.Automation.Shared.Steps;

// The steps of an organization that the suites share. A step class does what a user does and never narrates: the test
// calls Step(n, "…") with the number of the step in its own case, then the method. A shared action that covers several
// steps of a case has one method per step.
public sealed class OrganizationSteps
{
    // The report's property that names the project a test created, as sform -p takes it.
    public const string DisposableProjectProperty = "disposableProject";

    // What the models and outputs call the bare name of a disposable project.
    private const string DisposableProjectPlaceholder = "disposable-project";

    private readonly TestScope scope;
    private readonly PlatformTargetSettings target;
    private readonly IProjectCreator projects;

    // scope: the test's, whose user acts; target: the Target section, whose Organization gets the projects; projects: the
    // surface that creates them.
    public OrganizationSteps(TestScope scope, PlatformTargetSettings target, IProjectCreator projects)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(projects);

        this.scope = scope;
        this.target = target;
        this.projects = projects;
    }

    // A new project in Target:Organization for a test that changes project-wide state. The leased user must be an Owner
    // of the organization. The step leaves it there: the test, or the maintenance purge,
    // removes it (the data rules).
    //   - name: the bare name of the project, from the suite's generator, whose prefix its purge knows.
    //   - Without an Owner it throws an InvalidOperationException, and nothing is created. An exception of the surface
    //     passes through unchanged, because its message says what the surface showed.
    //   - Once the project exists, the report's property DisposableProjectProperty names its key, and the placeholder
    //     <disposable-project> its name.
    public async Task<DisposableProject> CreateDisposableProjectAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!scope.User.HasRole(PlatformRoles.Owner))
        {
            throw new InvalidOperationException(
                $"A disposable project needs an Owner of Target:Organization '{target.Organization}', and {scope.User} is none; mark the test [UserRole(Role.Owner)].");
        }

        await projects.CreateProjectAsync(target.Organization, name, cancellationToken);

        var project = new DisposableProject(target.Organization, name);
        scope.Properties[DisposableProjectProperty] = project.Key;
        scope.Placeholders.Set(DisposableProjectPlaceholder, name);
        return project;
    }
}
