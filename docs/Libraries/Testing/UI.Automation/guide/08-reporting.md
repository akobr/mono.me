# 08 Reporting

## What you will learn

How the results of a run reach a test management system without slowing a test down or failing it, and what stays on disk when the system is not there. How to send a finished run again, how a run gets its name, what happens to the tests that link no case, and which failures of a system the runtime tries again.

## The reporter contract

**The problem.** Every test management system has its own API for runs. The runtime must report to any of them through one contract. And a system that is slow, refuses a call or is down must never fail a test, because a test proves the application, not the reporting.

**The concept.** A **reporter**, `ITestRunReporter`, reports one run to one system. Its provider creates it for each run, from the provider's settings section ([07](07-cases-and-test-management.md#capabilities)):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ITestRunReporterProvider.cs#ITestRunReporterProvider -->
```csharp
public interface ITestRunReporterProvider : ITestManagementProvider
{
    // section: the Reporting:<System> section.
    ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run);
}
```

The runtime calls the reporter in a fixed order: `StartAsync` once, with the run and the planned tests, then `ReportAsync` with batches of results, then `CompleteAsync` once, with the summary, then `DisposeAsync`. `RunUrl` is the run's page in the system, once `StartAsync` created it:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ITestRunReporter.cs#ITestRunReporter -->
```csharp
public interface ITestRunReporter : IAsyncDisposable
{
    // The system's name, e.g. "Testiny"; matches the Reporting:<System> section and TestCaseAttribute.System.
    string System { get; }

    // Where the run can be seen, once StartAsync created it; printed at the end of the run and in the CI summary.
    Uri? RunUrl { get; }

    // plannedTests: every test the engine is about to run, so a reporter can put their cases into the run as not run.
    Task StartAsync(TestRunDescriptor run, IReadOnlyList<TestIdentity> plannedTests, CancellationToken cancellationToken);

    Task ReportAsync(IReadOnlyList<TestResultReport> results, CancellationToken cancellationToken);

    Task CompleteAsync(TestRunSummary summary, CancellationToken cancellationToken);
}
```

A reporter is called from a background consumer, never from a test. Every exception it throws is caught and becomes a warning of the run. `TestIdentity.Cases` holds only the links that apply to the reporter's system ([07](07-cases-and-test-management.md#case-links)).

A test's scope hands its result to the dispatcher when the test ends. Some tests have no scope: plain tests that derive from neither `AutomationTest` nor `UiTest`, tests that an attribute skips before their hooks run (`[RequiresEngine]`, a `$skip` variant), and tests that `GetSkipReason` skips before their scope exists. `[assembly: ReportResults]`, which every suite declares next to its setup ([02](02-first-test.md#the-setup-of-a-suite)), reports those when TUnit ends them, so a suite without it loses their results. A class marked `[Unreported]` is neither planned nor reported ([Unmapped tests](#unmapped-tests)).

`Reporting:Enabled` switches reporting on. `Reporting:Systems` selects the reporters; empty, it selects every registered provider whose section `Reporting:<System>` exists. The profile `reporting-testiny` of each suite sets both.

Testiny's reporter, `TestinyTestRunReporter`, makes a classic Testiny test run. At the start it puts every linked case of the planned tests into the run as not run (`Reporting:Testiny:PlanCasesAsNotRun`). Several tests may link one case, so a case gets the worst result of its tests, FAILED before BLOCKED before SKIPPED before PASSED:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Reporting.Testiny/src/TestinyTestRunReporter.cs#TestinyTestRunReporter.Rank -->
```csharp
private static int Rank(TestOutcome outcome)
{
    return outcome switch
    {
        TestOutcome.Passed => 0,
        TestOutcome.Skipped => 1,
        TestOutcome.Blocked => 2,
        _ => 3,
    };
}
```

At the end it writes the totals and the run's warnings into the run's description and closes the run.

**What goes wrong.**

- A reporter whose start failed gets nothing more, and the other reporters of the run go on: `{System}: nothing is reported to it in this run; the results stay in {path}.`
- Testiny refusing one case, one upload or one comment is a warning, and the rest of the run goes on.
- A run whose reporting stopped early is still closed in Testiny, with the reason in its description.
- The settings of a reporter are checked when the run starts; [07](07-cases-and-test-management.md#systems-and-providers) lists the messages.

**Reference.** [The reporter contract](../readme.md#the-reporter-contract) (the records of a run, a test and a result), [Testiny](../readme.md#testiny), [`Reporting`](../readme.md#reporting).

## The dispatcher and `results.jsonl`

**The problem.** A call to a system takes tens of milliseconds to seconds. A test that waited for it would run slower, and a test that failed with it would fail for the wrong reason. And a run of an hour must not lose its results when the system is down for five minutes.

**The concept.** The **dispatcher**, `ReportingDispatcher`, stands between the tests and the reporters. A finished test hands its report to the dispatcher and goes on. The dispatcher keeps one queue and one consumer per reporter, and sends the results in batches: `Reporting:BatchSize` results, or what arrived within `Reporting:FlushIntervalSeconds`. At the end of the run it drains the queues within `Reporting:CompleteTimeoutSeconds`, then completes each reporter.

The dispatcher also appends every report to **`results.jsonl`**, in the run's folder of artifacts: `<Execution:ArtifactsPath>/<RunId>/results.jsonl`. It writes the file in every run with a session, also with reporting off. The first line is the run with its planned tests, the tests that are reported. Each further line is one result. Next to it, `plan.json` holds every test the run selected, the unreported ones too, with its cases and constraints and without results ([11 The plan of a run](11-the-plan-of-a-run.md#the-plan-file)):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Reporting/ResultsFileLine.cs#ResultsFileLine -->
```csharp
internal sealed record ResultsFileLine(
    string Kind,
    TestRunDescriptor? Run = null,
    IReadOnlyList<TestIdentity>? PlannedTests = null,
    TestResultReport? Result = null);
```

`Kind` is `run` or `result`. The names are in camel case and the enumerations are strings. The settings' secrets are `***` in the file, as in every report. The end of the run logs `Results of the run: {Path}` and each reporter's `{System} run: {Url}`.

```mermaid
flowchart LR
    test["A test ends"] -->|"its report"| dispatcher["ReportingDispatcher"]
    dispatcher -->|"every report, at once"| file["results.jsonl"]
    dispatcher -->|"a queue per reporter, in batches"| testiny["Testiny's reporter"]
    dispatcher -->|"a queue per reporter, in batches"| other["Another reporter"]
    file -.->|"Reporting:ReplayFile, a later run"| dispatcher
```

**What goes wrong.**

- Results that the end of the run could not send are listed with the command that sends them again: `{System}: {n} result(s) were not sent within 120 s; send them again with Reporting:ReplayFile={path}.`
- A call that does not end in time: `{System}: {operation} did not finish within 120 s.`
- A run that crashed may end with a cut line. Reading the file skips it with a warning: `{path}, line {n}, was skipped: …`.
- A file that cannot be written leaves the run without its replay: `{file} could not be written, so this run cannot be replayed: …`.
- A start that fails before the reporters started creates no run in any system. A failed target check leaves `plan.json` and no `results.jsonl`.

**Reference.** [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl), [How a run works](../readme.md#how-a-run-works), [`Execution`](../readme.md#execution) (`ArtifactsPath`).

## Replaying a run

**The problem.** Testiny was down during a long run, or its key had expired. The run's results are in `results.jsonl`, but not in Testiny. Running the tests again costs the time of the run, and its results would differ.

**The concept.** A **replay** sends a `results.jsonl` through the reporters as a new run, in place of running tests. `Reporting:ReplayFile` names the file, relative to the test assembly's folder like `Execution:ArtifactsPath`. It needs `Reporting:Enabled`. It needs no target and no browser. Every test is skipped with the reason, and the reporters get the file's run and results. The runtime reads the file as a `ResultsFileContent`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Reporting/ResultsFileContent.cs#ResultsFileContent -->
```csharp
public sealed record ResultsFileContent(
    TestRunDescriptor? Run,
    IReadOnlyList<TestIdentity> PlannedTests,
    IReadOnlyList<TestResultReport> Results,
    IReadOnlyList<string> Warnings);
```

**Example.** The admin suite sends a run again to Testiny:

```bash
UITESTS_PROFILE=mock,reporting-testiny dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --test-parameter "Reporting:ReplayFile=TestResults/artifacts/<runId>/results.jsonl"
```

The skip reason of every test is `Reporting:ReplayFile is set: the run sends {file} to the reporters instead of running tests.`, and the log ends with `Replayed {n} result(s): {p} passed, {f} failed, {s} skipped, {b} blocked, {w} warning(s).`

**What goes wrong.**

- Reporting off: `Reporting:ReplayFile needs Reporting:Enabled=true.`
- A wrong path: `Reporting:ReplayFile {path} does not exist.`
- Another file: `Reporting:ReplayFile {path} has no run line; it is not a results file of this runtime.`
- A filter that selects no test replays nothing: TUnit runs no session hook for zero tests. Select at least one test.
- The paths of the artifacts in the file are absolute. A replay on another machine lists them as gone.
- No `plan.json`. A replay runs no test, so it writes no plan.

**Reference.** [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl) (Replay); the admin suite's [Testiny](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#testiny).

## Run names and descriptions

**The problem.** A system lists many runs. A reader must find the run of a branch, a build, a profile or a night, and see at a glance where the run ran.

**The concept.** `Reporting:RunName` is the pattern of the run's name. It takes placeholders, which are case-insensitive:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Reporting/RunNameFormatter.cs#RunNameFormatter.Placeholders -->
```csharp
public static IReadOnlyList<string> Placeholders { get; } =
    ["RunId", "Date", "Time", "Profile", "Provider", "Engine", "Device", "Branch", "Sha7", "BuildNumber", "Machine"];
```

`{Date}` is `yyyy-MM-dd` and `{Time}` is `HH:mm`, unless a .NET format follows a colon, as in `{Time:HH:mm}`. `{{` and `}}` are braces. A value that is not known is empty, and the spaces around it collapse. The CLI suite's name:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.json#$.Reporting.RunName -->
```json
"CLI automation {Date:yyyy-MM-dd} {Time:HH:mm} {Profile}"
```

A run of its own takes another pattern on the command line:

```bash
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --test-parameter Profile=reporting-testiny --test-parameter "Reporting:RunName=Nightly {Date:yyyy-MM-dd} {Engine} {Branch}"
```

`Reporting:RunDescription` is markdown with the same placeholders. Unset, the description is a table of the run's properties (`RunDescriptions.Table`): the target, the profile, the browser, the seed, the branch, the commit, the build and more. The properties hold no secret. `{Branch}`, `{Sha7}` and `{BuildNumber}` come from the variables of a GitHub Actions job (`RunEnvironment`): `GITHUB_HEAD_REF` or `GITHUB_REF_NAME`, `GITHUB_SHA` and `GITHUB_RUN_NUMBER`. On a developer's machine they are empty.

**What goes wrong.**

- An unknown placeholder: `Reporting:RunName: the placeholder {Brnch} is unknown; use one of {RunId}, {Date}, {Time}, {Profile}, {Provider}, {Engine}, {Device}, {Branch}, {Sha7}, {BuildNumber}, {Machine}.`
- An empty pattern: `Reporting:RunName must not be empty.`
- The patterns are checked only when reporting is on or in a replay. A wrong pattern in a run without reporting shows only when reporting is switched on.
- A name of a local run has no branch. Two local runs of one minute and one profile have the same name; `{RunId}` tells them apart.

**Reference.** [`Reporting`](../readme.md#reporting) (`RunName`, `RunDescription`).

## Unmapped tests

**The problem.** A test without a case is not in the system's run. It may be a new test that its author forgot to link, which nobody notices. Or it may be a check of the suite itself, which has no case on purpose.

**The concept.** An **unmapped test** is a test without a `[TestCase]` that applies to a reporter's system. `Reporting:UnmappedTests` decides what the run does about it:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Settings/UnmappedTestsPolicy.cs#UnmappedTestsPolicy -->
```csharp
public enum UnmappedTestsPolicy
{
    Ignore,
    Warn,
    Fail,
}
```

- `Ignore`, the default of both suites: nothing. Testiny's reporter uses the ids unchecked.
- `Warn`: a warning of the run for each system, with the tests. Testiny's reporter also checks the ids at the start.
- `Fail`: the warning, and the session fails at its end.

The policy counts the planned tests, the skipped ones too, and it applies only while a reporter runs. A class that is no part of the reported run, such as a check of the tests' narration, carries `[Unreported]`. Its tests are not planned and their results are not sent:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UnreportedAttribute.cs#UnreportedAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class UnreportedAttribute : Attribute;
```

**What goes wrong.**

- The admin suite's two maintenance tests, `PurgeAutomationData` and `PurgeDisposableTargets` of `AutomationDataTests`, are planned and have no case. With `Warn`, every run says `Testiny: 2 test(s) have no [TestCase]: AutomationDataTests.PurgeAutomationData, AutomationDataTests.PurgeDisposableTargets.` Leave them out with `--treenode-filter "/**[Category!=Maintenance]"`.
- With `Fail`, the same tests fail the session, even while they are skipped: `Reporting:UnmappedTests is Fail and 2 test(s) have no [TestCase]: PurgeAutomationData, PurgeDisposableTargets.`
- An id that is no case of the Testiny project is unmapped as well: `{n} [TestCase] id(s) are no test cases of project {ProjectId}, and their results are not reported: …`.

**Reference.** [`Reporting`](../readme.md#reporting) (`UnmappedTests`), the admin suite's [Testiny](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#testiny).

## Transient failures and retries

**The problem.** Systems throttle and time out. A reporter that gives up at the first `429` loses results that a second attempt would have sent. A reporter that tries everything again may create a run twice, or post a comment twice.

**The concept.** The dispatcher tries a call again when its failure is **transient**, up to `Reporting:MaxAttempts` attempts. The wait between attempts doubles from 1 s up to 60 s, and is at least the `RetryAfter` that the system sent. A reporter marks a failure as transient with a `TransientReporterException`. The dispatcher also counts some failures of .NET as transient:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Reporting/TransientFailures.cs#TransientFailures -->
```csharp
internal static class TransientFailures
{
    public static bool IsTransient(Exception exception, CancellationToken cancellationToken)
    {
        return exception switch
        {
            TransientReporterException => true,
            HttpRequestException http => http.StatusCode is null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError,
            TimeoutException => true,
            OperationCanceledException => !cancellationToken.IsCancellationRequested,
            IOException => true,
            _ => false,
        };
    }

    public static TimeSpan? RetryAfter(Exception exception)
    {
        return exception is TransientReporterException { RetryAfter: { } delay } ? delay : null;
    }
}
```

A cancellation that nobody asked for is a timeout of `HttpClient`, so it counts as transient.

A call that is tried again must not do its work twice. Testiny's reporter remembers what Testiny accepted, so a retried call repeats only what is missing. After a failure where Testiny may have done the work anyway, such as a timeout, the reporter does not send blindly again: a retried start first looks the run up, and an upload or a comment is given up with a warning. `429`, `408` and `503` are sent again.

A **test's** retry is another matter. `[ConfiguredRetry]` runs a failed test again ([06](06-selecting-and-shaping-runs.md#retries)). Only the last attempt is reported, and the report counts it (`Attempt`).

**What goes wrong.**

- A call that failed every attempt: `{System}: {operation} failed after {n} attempts: {Type}: {Message}`, where the operation is `starting the run`, `sending 20 result(s)` or `completing the run`.
- A long throttle can outlast `Reporting:MaxAttempts`. The results are still in `results.jsonl`, so [replay](#replaying-a-run) the run.
- A failure that is not transient, such as a `400`, is not tried again. It is a warning at once.

**Reference.** [The reporter contract](../readme.md#the-reporter-contract), [Testiny](../readme.md#testiny) (what is sent again), [Retries](../readme.md#retries).

## Try it

The dispatcher's own tests need nothing, no target and no secret: the batches, the retries, the drain at the end and `results.jsonl`.

```bash
dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test --filter-class "*ReportingDispatcherTests"
```

Testiny's reporter is tested against a fake HTTP handler, never against Testiny. It needs nothing either:

```bash
dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Testiny/test
```

A run against the mock target writes `results.jsonl` with reporting off. It needs the mock build of [03](03-browser-tests.md#try-it), and no secret:

```bash
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
```

The file is in `src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/TestResults/artifacts/<runId>/`, which the end of the run names: `ui-automation: Results of the run: …`. The same folder holds the run's `plan.json`. The [replay](#replaying-a-run) of that file needs the Testiny key in the user secrets, and it creates a new run in the Testiny project `2SP`.

## Where to go next

- [09 Recordings](09-recordings.md): what a run publishes besides its results.
- [15 Extending the platform](15-extending-the-platform.md): a reporter of another system.
- [16 Troubleshooting](16-troubleshooting.md): the messages of the settings and the warnings of a run.
