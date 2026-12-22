using System.IO.Abstractions;
using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Editing;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests;

// The base class of the CLI's tests: an AutomationTest (no browser up front) that runs the real sform out of process
// against Target:BaseUrl, as the leased pool user or as a machine.
//   - Sform(args) runs sform to its end in the user's signed-in home and the test's working directory and returns an
//     SformResult (exit code, output, JSON, assertions); StartSform returns a running SformProcess (the device code, a
//     prompt); StartSformInTerminal one in a pseudo terminal (mode T).
//   - The leased user's home (SFORM_HOME) is signed in through the device code the first time it is needed (the user's
//     first test in the session, or the target check), and its default project and editor are removed before each test;
//     [FreshSignIn] gives the test an empty home instead, [MachineOnly] leases no user.
//   - InProject(args) adds -p <org>.<project> -v <view> of the project the acting role works in ([UserRole],
//     Target:RoleProjects), as the catalogue's rule says: a test starts with no default project.
//   - AsMachine("<name>") runs as a pre-provisioned machine (Machines:<name>), CreateMachineAsync creates one that the
//     cleanup deletes (as the leased user or another, MachineCreation).
//   - CreateDisposableProjectAsync creates a project of the test's own and acts in it (UseProject), AsGrantedUserAsync
//     gives another pool user a role there (the "second user" of a P case); AsAnotherUserAsync, ArrangeAsAsync and
//     AsRoleUserAsync lease another pool user (CliTest.SignIn.cs, CliTest.Roles.cs).
//   - EventuallyAsync re-reads until a check passes, within a window: what the API serves from a cache of its instance
//     (shared certificates, trusted issuers, machine and key/value policies) shows a change another instance made only
//     when that cache expires.
//   - Every run is attached as sform-<n>.txt (redacted); AddSecret registers a secret the test came by. The working
//     directory and the homes are outside the artifacts (SformHomes).
//   - Every run goes into the test's output model as a command (RunObserver): of runs that repeat one another, the
//     poll of EventuallyAsync and a run again after a renewed session, only the last. The working directory is <work>
//     there, the test's home <home>, the generated names <prj-1>, <rst-1>, … (CliData).
//   - In recording mode (the recording profile) every run and every assertion of SformResult goes to the scope's
//     terminal (TestScope.Terminal), and Verify records any other check: recording.cast, recording.webm and the
//     timeline at the end. The sign-in a run needs first, or a renewal of an expired session, is neither recorded nor
//     observed; a test that signs in on purpose (SignInAsync) is both. Nor are the runs of the cleanup observed.
// TUnit creates an instance per attempt, so everything here belongs to one attempt. The roles and the skips are in
// CliTest.Roles.cs, the sign-in in CliTest.SignIn.cs, the machines in CliTest.Machines.cs, a disposable project in
// CliTest.Projects.cs.
public abstract partial class CliTest : AutomationTest
{
    // What the CLI prints for a 401, or a 403 without a message of the server (ApiRefusal.GeneralMessage of the CLI).
    public const string GeneralRefusal = "You are not authorized to execute the command or you don't have access to requested resources.";

    // How long EventuallyAsync waits between two reads by default.
    protected static readonly TimeSpan EventuallyInterval = TimeSpan.FromSeconds(5);

    private readonly List<Func<Task>> cleanups = [];
    private readonly List<SformHome> testHomes = [];
    private readonly List<SformProcess> processes = [];
    private readonly RunObserver runs;
    private SformRunner? runner;
    private int unrecorded;
    private SformHome? home;
    private CliData? cliData;
    private string? workingDirectory;

    protected CliTest()
    {
        runs = new RunObserver(ObserveRun);
    }

    protected CliTarget Target => Settings.Bind<CliTarget>(PlatformTargetSettings.Section);

    protected CliSettings Cli => Settings.Bind<CliSettings>(CliSettings.Section);

    protected MachineCatalog Machines => Settings.Bind<MachineCatalog>(MachineCatalog.Section);

    // The generated names of this attempt (seeded): annotation keys (<rst>), key-value keys, values, labels; each named
    // in the test's placeholders.
    protected CliData CliData => cliData ??= new CliData(Data, Session.RunId, Placeholders);

    // The runner of this attempt (its runs are numbered sform-1.txt, sform-2.txt, …).
    protected SformRunner Runner => runner ??= CreateRunner();

    // The file system of the session (TestableIO): files the test writes or reads around sform's runs.
    protected IFileSystem FileSystem => Session.FileSystem;

    // The current directory of the test's runs, where the files sform reads or writes (-i, -o, -e, export zips, a
    // GITHUB_ENV file) live: a folder of the test under <temp>/sform-automation/<run id>/work/, outside the artifacts
    // (it may hold a private key or a resolved secret). Removed when the test passes; kept when it does not (or with
    // Cli:KeepWorkingDirectories), and then the list of its files is attached (work-files.txt). Attach a file a failure
    // needs with AttachFileAsync, which redacts it. The models and outputs call it <work>, also with '/' for '\'.
    protected string WorkingDirectory
    {
        get
        {
            if (workingDirectory is null)
            {
                var directory = SformHomes.NewWorkingDirectory(
                    Session,
                    $"{GetType().Name}.{TestContext.Current?.Metadata.TestDetails.MethodName ?? "test"}");
                workingDirectory = Placeholders.Set("work", directory, directory.Replace('\\', '/'));
            }

            return workingDirectory;
        }
    }

    // The home of the test's user runs: the leased user's for the session (default project and editor removed before the
    // test), an empty one of the test with [FreshSignIn], an empty machine home with [MachineOnly]. The models and
    // outputs call it <home>.
    protected SformHome Home => home ??= CreateHome();

    // A run as a command of the output model: its command line, its exit code and its texts whole, so a secret over
    // several lines is found; in a terminal its screen alone, which holds both streams.
    internal static CommandOutput CommandOf(SformResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsTerminal
            ? new CommandOutput(result.CommandLine, result.ExitCode, string.Empty, string.Empty, result.PlainStdOut)
            : new CommandOutput(result.CommandLine, result.ExitCode, result.PlainStdOut, result.PlainStdErr);
    }

    // Runs sform as the leased user (signed in first when the home is not yet) in Home and WorkingDirectory.
    protected Task<SformResult> Sform(params string[] arguments)
    {
        return Sform(new SformRunOptions(), arguments);
    }

    // Runs sform with the options: a machine (AsMachine), another home (FreshHome()), input, variables, a timeout. Of a
    // run that goes again after a renewed session, only the second is observed.
    protected async Task<SformResult> Sform(SformRunOptions options, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(arguments);

        var complete = Complete(options);
        return await runs.OnlyLastAsync(async again =>
        {
            await EnsureSignedInFor(complete);
            var result = await Runner.RunAsync(arguments, complete);
            return await RenewExpiredSessionAsync(arguments, complete, result, again);
        });
    }

    // A check of the test that is not an assertion of SformResult (e.g. Shouldly on a run's JSON), shown in a recording
    // as a caption: the sentence says what holds ("the list has 3 annotations"). The check's exception is rethrown.
    protected void Verify(string sentence, Action check)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sentence);
        ArgumentNullException.ThrowIfNull(check);
        try
        {
            check();
        }
        catch (Exception exception)
        {
            Scope.Terminal?.Verification(sentence, false, exception.Message.Split('\n', 2)[0]);
            throw;
        }

        Scope.Terminal?.Verification(sentence, true);
    }

    protected async Task Verify(string sentence, Func<Task> check)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sentence);
        ArgumentNullException.ThrowIfNull(check);
        try
        {
            await check();
        }
        catch (Exception exception)
        {
            Scope.Terminal?.Verification(sentence, false, exception.Message.Split('\n', 2)[0]);
            throw;
        }

        Scope.Terminal?.Verification(sentence, true);
    }

    // Starts sform and returns while it runs (see SformProcess); disposed (killed when still running) at the end of the
    // test at the latest.
    protected Task<SformProcess> StartSform(params string[] arguments)
    {
        return StartSform(new SformRunOptions(), arguments);
    }

    protected async Task<SformProcess> StartSform(SformRunOptions options, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(arguments);

        var complete = Complete(options);
        await EnsureSignedInFor(complete);
        var process = await Runner.StartAsync(arguments, complete);
        lock (processes)
        {
            processes.Add(process);
        }

        return process;
    }

    // Starts sform in a pseudo terminal (mode T; the test is [Terminal]): expect a prompt's text, send keys and lines.
    protected Task<SformProcess> StartSformInTerminal(params string[] arguments)
    {
        return StartSform(new SformRunOptions { Terminal = true }, arguments);
    }

    protected Task<SformProcess> StartSformInTerminal(SformRunOptions options, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(options);
        return StartSform(options with { Terminal = true }, arguments);
    }

    // The arguments and the context options of the acting role's project: -p <org>.<project> -v <view>.
    protected string[] InProject(params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return [.. arguments, "-p", ProjectKey, "-v", View];
    }

    // Runs sform with the arguments as the leased user until the result passes the check, at most for within (a run every
    // 5 s), and returns the last result, which the test then checks as usual: a read the API serves from a cache of its
    // instance shows a change another instance made only when that cache expires. A read that passes at once returns at
    // once. Each run is attached.
    protected Task<SformResult> EventuallyAsync(Func<SformResult, bool> passes, TimeSpan within, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return EventuallyAsync(() => Sform(arguments), passes, within);
    }

    // The same for any read (another actor's run, a machine's, the rows of several pages): read until passes says so, at
    // most for within, every interval (5 s by default); returns the last read. Only the runs of the last read are
    // observed.
    protected async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> passes, TimeSpan within, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(passes);

        var cancellation = TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None;
        var deadline = DateTimeOffset.UtcNow + within;
        return await runs.OnlyLastAsync(async again =>
        {
            while (true)
            {
                again();
                var result = await read();
                if (passes(result) || DateTimeOffset.UtcNow >= deadline)
                {
                    return result;
                }

                await Task.Delay(interval ?? EventuallyInterval, cancellation);
            }
        });
    }

    // A new empty home of this test (removed at its end), e.g. for a second, separate sign-in; <home-n> in the outputs.
    protected SformHome FreshHome()
    {
        var created = SformHomes.NewForTest(Session, SformHomeKind.Fresh);
        Placeholders.Next("home", created.Path);
        lock (testHomes)
        {
            testHomes.Add(created);
        }

        return created;
    }

    // A secret the test came by (a value it set, a key a command printed): masked from now on in the attachments, the
    // report and the messages of the assertions. sform's own printed credentials are found by the runner already.
    protected void AddSecret(string value)
    {
        Scope.AddSecret(value);
    }

    // Writes a file into the working directory (UTF-8 without a BOM) and returns its full path.
    protected async Task<string> WriteFileAsync(string relativePath, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);

        var path = FileSystem.Path.GetFullPath(FileSystem.Path.Combine(WorkingDirectory, relativePath));
        FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(path)!);
        await FileSystem.File.WriteAllTextAsync(path, content, new System.Text.UTF8Encoding(false));
        return path;
    }

    // The text of a file of the working directory (or an absolute path).
    protected Task<string> ReadFileAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return FileSystem.File.ReadAllTextAsync(FileSystem.Path.Combine(WorkingDirectory, path));
    }

    // Attaches a text file the test or sform wrote, redacted (Scope.Redact), as <name>.
    protected async Task AttachFileAsync(string path, string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = FileSystem.Path.Combine(WorkingDirectory, path);
        var text = await FileSystem.File.ReadAllTextAsync(full);
        await Scope.AttachTextAsync(name ?? FileSystem.Path.GetFileName(full), text, ArtifactKind.Other);
    }

    // Mode E: the fake editor (src/Platform/Cli.AutomationTests/editor) becomes the editor of the home (Home by default).
    // Pass what it does to each run with editor.With(EditorChange.Replace(…) | Merge(…) | None | Invalid | Exit(n) |
    // Sequence(…)) (one With call per sform run), and read what sform gave it in that run with editor.ReadLog(options);
    // its log and the changes' files are in the working directory (fake-editor/<id>/). Call it once per home: a second
    // call for the same home makes a new FakeEditor with a log of its own.
    //   var editor = await UseEditorAsync();
    //   var options = editor.With(EditorChange.Merge("""{ "a": 2 }"""));
    //   (await Sform(options, InProject("story", "config", "edit", key, "-y"))).ShouldSucceed();
    //   await Assert.That(editor.ReadLog(options).Single().OriginalJson()!["a"]!.GetValue<int>()).IsEqualTo(1);
    protected async Task<FakeEditor> UseEditorAsync(SformHome? home = null)
    {
        var editor = new FakeEditor(WorkingDirectory, FileSystem);
        await UseEditorAsync(editor.Command, home);
        return editor;
    }

    // Mode E with another program: the editor of the home (Home by default) becomes the custom command, in the editor
    // section of sform.settings.json ({ "editor": { "editorType": "Custom", "customCommand": "<program> [arguments]" } },
    // as sform account settings editor custom --command writes it); ResetDefaults removes it before the next test of the home. sform appends the quoted path of the file to edit and splits the command
    // at its first space (EditorService.ParseCustomCommand), so the program's path must contain no space.
    protected async Task UseEditorAsync(string customCommand, SformHome? home = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customCommand);

        var target = home ?? Home;
        target.WriteSettingsSection("editor", new System.Text.Json.Nodes.JsonObject
        {
            ["editorType"] = "Custom",
            ["customCommand"] = customCommand,
        });
        await Task.CompletedTask;
    }

    // Runs at the end of the attempt, in reverse order of registration, before the homes of the test are removed.
    protected void OnCleanUp(Func<Task> cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        lock (cleanups)
        {
            cleanups.Add(cleanup);
        }
    }

    // Kills what still runs, runs the registered cleanups (the first failure fails a passing attempt), removes the test's
    // own homes. A derived class that overrides it calls the base.
    protected override async Task CleanUpAsync()
    {
        Exception? failure = null;
        SformProcess[] running;
        lock (processes)
        {
            running = [.. processes];
        }

        foreach (var process in running)
        {
            await process.DisposeAsync();
        }

        Func<Task>[] registered;
        lock (cleanups)
        {
            registered = [.. cleanups];
        }

        foreach (var cleanup in registered.Reverse())
        {
            try
            {
                await cleanup();
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        }

        SformHome[] homes;
        lock (testHomes)
        {
            homes = [.. testHomes];
        }

        foreach (var testHome in homes)
        {
            SformHomes.Remove(testHome, FileSystem);
        }

        await EndWorkingDirectoryAsync(failure is null);
        await base.CleanUpAsync();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    // A finished run that the test asked for: into the output model (of repeated runs only the last, RunObserver) and to
    // the recording's terminal at once.
    private protected void OnFinished(SformResult result)
    {
        if (Volatile.Read(ref unrecorded) != 0)
        {
            return;
        }

        runs.Finished(result);
        Record(result);
    }

    // A run that RunObserver lets through, into the current step of the output model. ObserveRun and Record are the
    // seams of the self test of this wiring (CliTestRunsSelfTests), which has no scope.
    private protected virtual void ObserveRun(SformResult result)
    {
        Scope.Output.ObserveCommand(CommandOf(result));
    }

    // A finished run to the recording's terminal: its command line and its lines (both streams, or the terminal's screen)
    // as they arrived.
    private protected virtual void Record(SformResult result)
    {
        if (Scope.Terminal is not { } terminal || Volatile.Read(ref unrecorded) != 0)
        {
            return;
        }

        terminal.Run(new TerminalRun(
            result.CommandLine,
            [.. result.Timeline.Select(line => new TerminalLine(line.At, line.Text, StreamName(line.Stream)))],
            result.ExitCode,
            result.Duration,
            [.. result.Inputs.Select(input => new TerminalLine(input.At, input.Text, "in"))],
            result.WorkingDirectory,
            result.SformVariableNames));
    }

    // Runs what the test did not ask for (a sign-in a run needs) without recording or observing it.
    private protected async Task<T> UnrecordedAsync<T>(Func<Task<T>> action)
    {
        Interlocked.Increment(ref unrecorded);
        try
        {
            return await action();
        }
        finally
        {
            Interlocked.Decrement(ref unrecorded);
        }
    }

    // Removes the working directory of a test that passed; keeps the one of a test that did not (or every one with
    // Cli:KeepWorkingDirectories) and attaches the list of its files, not their contents.
    private async Task EndWorkingDirectoryAsync(bool cleanupsPassed)
    {
        if (workingDirectory is not { } directory || !FileSystem.Directory.Exists(directory))
        {
            return;
        }

        var passed = cleanupsPassed && TestContext.Current?.Execution.Result?.State is TestState.Passed;
        if (passed && !Cli.KeepWorkingDirectories)
        {
            SformHomes.RemoveDirectory(directory, FileSystem);
            return;
        }

        var files = FileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => $"{FileSystem.Path.GetRelativePath(directory, file)} ({FileSystem.FileInfo.New(file).Length} bytes)")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var listing = $"The working directory of the test (kept, outside the artifacts): {directory}\n\n{(files.Length == 0 ? "(no files)" : string.Join('\n', files))}\n";
        await Scope.AttachTextAsync("work-files.txt", listing, ArtifactKind.Other);
    }

    private SformRunner CreateRunner()
    {
        var cli = Cli;
        return new SformRunner(new SformRunnerOptions
        {
            CliPath = cli.Path,
            Timeout = TimeSpan.FromMilliseconds(cli.TimeoutMs),
            BaseUrl = Target.BaseUrl,
            WorkingDirectory = WorkingDirectory,
            Redact = Scope.Redact,
            AddSecret = Scope.AddSecret,
            Attach = (name, text) => Scope.AttachTextAsync(name, text),
            Finished = OnFinished,
            Verified = (sentence, held, failure) =>
            {
                if (Volatile.Read(ref unrecorded) == 0)
                {
                    Scope.Terminal?.Verification(sentence, held, failure);
                }
            },
            CancellationToken = TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None,
            FileSystem = FileSystem,
        });
    }

    // The stream of a line in the recording's log.
    private static string StreamName(SformStream stream)
    {
        return stream switch
        {
            SformStream.StdErr => "err",
            SformStream.Terminal => "tty",
            _ => "out",
        };
    }

    // The test's home, <home> in the models and outputs, also with '/' for '\'.
    private SformHome CreateHome()
    {
        SformHome created;
        if (!LeasesUser)
        {
            created = NewMachineHome();
        }
        else if (HasCategory(CliCategories.FreshSignIn))
        {
            created = FreshHome();
        }
        else
        {
            created = SformHomes.ForUser(Session, User);
            created.ResetDefaults();
        }

        Placeholders.Set("home", created.Path, created.Path.Replace('\\', '/'));
        return created;
    }

    // A new empty machine home of this test (removed at its end); <home-n> in the outputs.
    private SformHome NewMachineHome()
    {
        var created = SformHomes.NewForTest(Session, SformHomeKind.Machine);
        Placeholders.Next("home", created.Path);
        lock (testHomes)
        {
            testHomes.Add(created);
        }

        return created;
    }

    // The options with the test's defaults: a machine's runs in an empty machine home of their own, a run without
    // SFORM_HOME with an empty home as its HOME, the user's in Home, all in WorkingDirectory.
    private SformRunOptions Complete(SformRunOptions options)
    {
        return options with
        {
            Home = options.Home ?? (options.Machine is not null ? NewMachineHome() : options.WithoutHome ? FreshHome() : Home),
            WorkingDirectory = options.WorkingDirectory ?? WorkingDirectory,
        };
    }
}
