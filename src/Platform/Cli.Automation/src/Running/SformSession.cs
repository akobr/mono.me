using System.IO.Abstractions;
using _42.Platform.Cli.Automation.Access;
using _42.Testing.UI.Automation.Runtime;

namespace _42.Platform.Cli.Automation.Running;

// The runs of sform as machines of one attempt, for a test that is no CliTest: each in an empty home of its own, all in
// one working directory, attached as sform-<n>.txt and observed as commands. It knows no test engine.
//   - scope: the attempt's; its session gives the Cli section (SformRunnerOptions.For), the file system and the run id.
//   - apiBaseUrl: the Storyteller API with /api, the runner's BaseUrl; a machine's run takes its STORYTELLER_ENDPOINT.
//   - name: the test, <Class>.<Method>, which names its working directory.
// A journey makes one at the first use of JourneyTest.Sform, and ends it in its clean-up (JourneyTest.CleanUpAsync); the
// working directory and the homes come with the first run. Two runs may start at once: they share the working directory
// and the runner, which numbers them. CliTest keeps its own care of the homes, the sign-ins and the recordings.
public sealed class SformSession(TestScope scope, string apiBaseUrl, string name, CancellationToken cancellation)
{
    // Guards the homes and the two members made at their first use.
    private readonly object gate = new();
    private readonly List<SformHome> homes = [];
    private SformRunner? runner;
    private string? workingDirectory;

    // The current directory of the runs, made at the first use (SformHomes.NewWorkingDirectory with name) and registered
    // as the placeholder <work>, also with '/' for '\'. It is outside the artifacts: an export may hold a secret.
    public string WorkingDirectory
    {
        get
        {
            lock (gate)
            {
                if (workingDirectory is null)
                {
                    var directory = SformHomes.NewWorkingDirectory(scope.Session, name);
                    workingDirectory = scope.Placeholders.Set("work", directory, directory.Replace('\\', '/'));
                }

                return workingDirectory;
            }
        }
    }

    // The file system of the session, for the files the runs write into WorkingDirectory.
    internal IFileSystem FileSystem => scope.Session.FileSystem;

    // The runner of the session: its runs are numbered sform-1.txt, sform-2.txt, …, and each finished run goes into the
    // current step of the output model.
    private SformRunner Runner
    {
        get
        {
            lock (gate)
            {
                return runner ??= new SformRunner(SformRunnerOptions.For(scope, apiBaseUrl, WorkingDirectory, cancellation) with
                {
                    Finished = result => scope.Output.ObserveCommand(result.ToCommandOutput()),
                });
            }
        }
    }

    // Runs sform to its end as the machine, in a new empty home (<home-n> in the outputs) and WorkingDirectory; a run that
    // takes longer than Cli:TimeoutMs is killed and fails (SformTimeoutException), as in the CLI suite. The runner masks
    // the machine's secrets from this run on; register a key earlier with TestScope.AddSecret.
    public Task<SformResult> RunAsync(MachineCredentials machine, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(arguments);

        var home = SformHomes.NewForTest(scope.Session, SformHomeKind.Machine);
        scope.Placeholders.Next("home", home.Path);
        lock (gate)
        {
            homes.Add(home);
        }

        return Runner.RunAsync(arguments, new SformRunOptions { Machine = machine, Home = home });
    }

    // Removes the homes, and ends the working directory (SformHomes.EndWorkingDirectoryAsync): kept when the attempt did
    // not pass, or with Cli:KeepWorkingDirectories, with the list of its files as work-files.txt.
    public async Task CleanUpAsync(bool passed)
    {
        SformHome[] made;
        string? directory;
        lock (gate)
        {
            made = [.. homes];
            homes.Clear();
            directory = workingDirectory;
        }

        foreach (var home in made)
        {
            SformHomes.Remove(home, FileSystem);
        }

        if (directory is not null)
        {
            var keep = !passed || scope.Session.Settings.Bind<CliSettings>(CliSettings.Section).KeepWorkingDirectories;
            await SformHomes.EndWorkingDirectoryAsync(scope, directory, keep);
        }
    }
}
