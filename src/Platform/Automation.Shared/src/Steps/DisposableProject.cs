namespace _42.Platform.Automation.Shared.Steps;

// A project that a test created for itself (OrganizationSteps.CreateDisposableProjectAsync), and the one form of its
// address.
public sealed record DisposableProject(string Organization, string Project)
{
    // "<organization>.<project>": what sform -p takes.
    public string Key => $"{Organization}.{Project}";
}
