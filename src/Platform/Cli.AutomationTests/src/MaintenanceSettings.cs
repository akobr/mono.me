namespace _42.Platform.Cli.AutomationTests;

// The Maintenance section: the purge of the disposable projects and organizations that earlier runs left behind
// (Maintenance/DisposableTargetMaintenance). Nothing is deleted unless a run sets Purge (--test-parameter
// Maintenance:Purge=true or UITESTS_Maintenance__Purge=true). Read with Settings.Bind<MaintenanceSettings>("Maintenance");
// the defaults are in testsettings.json.
public sealed class MaintenanceSettings
{
    public const string Section = "Maintenance";

    // Whether PurgeDisposableTargets runs; false (the default everywhere) skips it.
    public bool Purge { get; set; }

    // Only the targets of runs that started more than this many hours ago (the run id in their names) are deleted and
    // purged, so a running test never loses its project.
    public int OlderThanHours { get; set; } = 24;

    // No delete or purge starts after this many seconds; what is left, the next run continues. Within the API's step-up
    // window (10 minutes), so the sign-in of the first Owner still counts at the end.
    public int BudgetSeconds { get; set; } = 420;
}
