# 09 Recordings

## What you will learn

How a test becomes a narrated recording: a video with captions, chapters and a timeline of its steps and checks, for a test with a browser and for a test of a command-line tool. What the input and output models of each attempt hold, and how the output diff shows what a change did to the product's answers. How a recording set is named, published to its case, kept in a recording store and watched in the recording player. How the tools pick the tests to record, warn about old recordings, and review each recording against its case.

## The recording mode

**The problem.** A result says that a test passed. It does not say what the test did. A reader has to read the code, or open a trace that holds the pool user's cookies. The case in the test management system says what should happen, but nothing shows that the test checks it.

**The concept.** The recording mode is `Recording:Enabled`. Both suites switch it on with their `recording` profile, combined with a target profile: `UITESTS_PROFILE=mock,recording`. In this mode every test with a page records a video, `recording.webm`, with Playwright's screencast:

- It works with local browsers only.
- `Browser:SlowMoMs` paces the actions for people, and each action shows a cursor and a label.
- The screencast is the video, so `Execution:Video` is not used.
- The scope always traces, because the timeline and the captions are built from the trace.
- The target check is not recorded.

A recorded test is slower than the same test without the mode: each action takes more than a second.

**Example.** The `Recording` section of the admin suite's `recording` profile. `ChapterCards` `false` leaves out the title card at the start of each step, so a video is about a third as long:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.recording.json#$.Recording -->
```json
{
  "Enabled": true,
  "ChapterCards": false,
  "Width": 1280,
  "Height": 800,
  "Quality": 80,
  "Review": {
    "Enabled": true,
    "Anthropic": {
      "Model": "claude-sonnet-5-5"
    }
  }
}
```

**What goes wrong.**

- Recording on BrowserStack. The settings do not load, and their list of errors under "The UI automation settings are not valid:" has `Recording:Enabled needs Browser:Provider Local; it is BrowserStack.`
- A video policy left on. It is only a warning: `Recording:Enabled records recording.webm with the screencast; Execution:Video OnFailure is not used.`
- Keys that the app times together, such as a chained shortcut that it drops 800 ms after its last key. With the action label each key takes more than a second, so the test passes without the mode and fails with it. Send such keys in one Playwright call: `Keyboard.TypeAsync("gc")`, not one `PressAsync` per key.

**Reference.** [Recording mode](../readme.md#recording-mode) and the settings of [`Recording`](../readme.md#recording); the plan was [Recording Mode with Narrated Test Videos](../specs/2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md).

## Narration and its checks

**The problem.** A video helps only when its steps are the steps of its case. A test that leaves out a step, numbers it wrong or links another case gives a recording that reads as another case. Nobody sees that until a reviewer watches it.

**The concept.** A test narrates its case with one `Step(n, "…")` per step of the case, in order ([03 Browser tests](03-browser-tests.md) is the home of `Step`). In the recording mode each step becomes:

- a chapter of the video;
- the top line of the captions, for the step's whole time;
- a step of the timeline, with the case step's expected result.

The expected results, the case's title and its link come from the case system ([07 Cases and test management](07-cases-and-test-management.md)). Without them the recording still has its steps.

The admin suite checks its narration without a target. `NarrationTests` reads each test's `[TestCase]` and `Step` calls from the source with Roslyn. It compares them with `Narration/case-steps.json`, a snapshot of the steps of every linked case. A method with variants in the JSON models of its class ([10 Scenario models](10-scenario-models.md)) is one test per variant. Each variant links its `$case`, or else the method's `[TestCase]`, and the method's steps are checked against the case of each variant. Its three tests:

- `NarratedTests_StartEveryStepOfTheirCase_InOrder`: a narrated test links one case, and its numbers are 1 to the case's step count, in order.
- `TheTestsOfANarratedArea_AreNarrated`: every test of a narrated area links its case and narrates it.
- `TheSnapshot_HasEveryCaseOfTheTests_AndNoOther`: the snapshot is current. It names the test of a variant `<Class>.<Method>(<variant>)`, and `<Class>.<Method>` for a case that several variants of the method share.

They are the category `Narration` and `[Unreported]`, so no test run reporter plans or reports them.

**Example.** `SignInTests.SignIn_ShowsOrganizations` narrates the two steps of its case, `Step(1, "Open the Organizations page")` and `Step(2, "Look at the target organization's card")` ([03, `UiTest`](03-browser-tests.md#uitest) has the test). Its case in the snapshot is below. The test titles each step with the UI's strings ("Open the Organizations page" for the case's "Open /orgs"); the expected results come from the case:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/case-steps.json#$.cases[0] -->
```json
{
  "id": "1",
  "test": "SignInTests.SignIn_ShowsOrganizations",
  "steps": [
    { "number": 1, "action": "Open /orgs", "expected": "The heading 'Organizations' and the button 'User menu for <name>' are visible" },
    { "number": 2, "action": "Look at the target organization's card", "expected": "A link '<organization>' and, in its card, the project link '<project> <role>' to /<organization>/<project>/default/annotations" }
  ]
}
```

**What goes wrong.**

- A step left out or numbered wrong. The first check names the test, its file and line, and the numbers it wants. From the check's own tests: `SampleTests.Skipping (Tests/Annotations/SampleTests.cs:12): the steps are 1, 3; case SMP-NAR-02 has 3 steps, so they are 1, 2, 3.`
- A number the check cannot read, such as a computed one: `…: Step(…, "<title>") has a number the check cannot read; give it as a literal or a constant.`
- A new test, or a case missing from `case-steps.json`. The snapshot check fails and prints the command that reads the snapshot again: `Update the snapshot: UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/CaseStepsSnapshotUpdate/*"`. It needs the Testiny key in the user secrets. The check compares the committed snapshot only and never reads Testiny: after a case or its steps change in Testiny, run the update yourself.
- The test assembly outside the repository. The checks skip: "The test assembly runs outside the repository, so the tests' sources and case-steps.json are not at hand."

**Reference.** [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test) in the admin suite, and [Steps](../readme.md#steps) in the reference.

## The timeline, captions and chapters

**The problem.** A video alone shows what happened, but not why each moment matters. A reader wants to jump to step 3, see what the case expects there, and see which checks passed.

**The concept.** At the end of a recorded test the scope builds the timeline from the trace (`TimelineBuilder`). Every time is in milliseconds from the video's first frame. The scope then writes four files into the test's artifacts:

- `timeline.json`, schema `42.ui-automation.timeline.v1`: the test and its cases, the run (commit, branch, pull request, target, browser), the video, and the steps with their actions and verifications.
- `recording.vtt`: WebVTT captions. The step stays on the top line; each verification shows at the bottom from the moment it was decided, with `✔` or `✘`.
- `chapters.vtt`: one chapter per step, and "Preparation" for what the test does before its first step.
- `recording.srt`: the captions for desktop players and video editors.

Next to them are the attempt's `input.json` and `output.json`, which every attempt writes with the default settings, recorded or not ([The input and output models](#the-input-and-output-models)).

A verification is one `Expect(…)` of the test, or one check that the test wrapped in `Verify("<what holds>", () => …)`. The text of an `Expect` comes from the locator, so `Locator.Describe("…")` in a page object names a locator whose generated text reads badly. The text of a `Verify` is its sentence ([03, Steps and `Because`](03-browser-tests.md#steps-and-because)).

**Example.** A step of the timeline. `Label` is how the captions and chapters name it:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/TimelineStep.cs#TimelineStep -->
```csharp
public sealed record TimelineStep(
    int Index,
    int? CaseStep,
    string Title,
    string? Expected,
    double StartMs,
    double EndMs,
    string Outcome,
    IReadOnlyList<TimelineEvent> Events)
{
    // How the step is named in the captions and chapters: "Step 2 · Click Bulk create".
    public string Label => $"Step {CaseStep ?? Index} · {Title}";
}
```

And the caption of a verification, its `because` sentence when the test gave one ([03 Browser tests](03-browser-tests.md) is the home of `Because`):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/TimelineEvent.cs#TimelineEvent.Caption -->
```csharp
public string Caption => $"{(Passed ? "✔" : "✘")} {Because ?? Text}";
```

**What goes wrong.**

- No trace. The recording keeps its video, but the scope warns: `<test>: the recording has no trace, so it gets no timeline or captions.`
- A long generated value in a caption, such as a key. The captions shorten a quoted value longer than 40 characters in the middle; `timeline.json` keeps it whole.
- A caption that reads badly, such as a count of 0 that means "no toast". Give it a sentence with `Because("…")` before the `Expect`.
- A check that the recording does not show. A wait for a condition of the page (`WaitForFunctionAsync`), an assertion of TUnit on a downloaded file or on a request, and a read of the page in C# leave no verification, so the QA review reports the step as a gap although the test checks it. Wrap the check in `Verify`, or end the wait with an `Expect`.

**Reference.** [Recording mode](../readme.md#recording-mode), "The files" and "How the timeline is built".

## Terminal recordings

**The problem.** A test of a command-line tool has no page, so it has no screencast. Its evidence is the commands it ran, what they printed and what the test checked. A log of that is hard to follow, and its real waits are long.

**The concept.** A scope without a browser that is recorded has a terminal, `TestScope.Terminal`, a `TerminalRecorder`. Three things feed it:

- the tool's runner reports each finished run (`Run`): the command line, the lines it printed with their times, and the exit code;
- the test's checks report each verification (`Verification`): a sentence, whether it held, and why not;
- the scope marks each step.

At the end, `TerminalComposer` puts them on the recording's own clock: each command typed after the prompt, its output with long gaps cut to `Recording:Terminal:MaxIdleMs`, and each verification holding the frame. The scope writes `recording.cast` (asciicast v2) and `recording.log` (the whole record with the real times). Then it renders `recording.webm` in Chromium, at the same size as a page's recording, and writes the timeline and the captions as for a page. In the CLI suite, every assertion of `SformResult` and every `Verify("…", …)` is a verification ([04 Tests without a browser](04-tests-without-a-browser.md) is their home).

**Example.** A finished run, as the runner reports it. `Input`, `WorkingDirectory` and `Variables` go into the log only, and `Variables` holds names, never values:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/Terminal/TerminalRun.cs#TerminalRun -->
```csharp
public sealed record TerminalRun(
    string CommandLine,
    IReadOnlyList<TerminalLine> Lines,
    int ExitCode,
    TimeSpan Duration,
    IReadOnlyList<TerminalLine>? Input = null,
    string? WorkingDirectory = null,
    IReadOnlyList<string>? Variables = null);
```

A check becomes a caption through the recorder's `Verification`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/Terminal/TerminalRecorder.cs#TerminalRecorder.Verification -->
```csharp
public void Verification(string text, bool passed, string? error = null)
{
    ArgumentException.ThrowIfNullOrWhiteSpace(text);
    Add(new TerminalEntry(TerminalEntryKind.Verification, Text: text.Trim(), Passed: passed, Error: error));
}
```

**What goes wrong.**

- A test that ran no command. It records nothing, and that is not an error.
- A check that the recording does not show. An assertion that is not `SformResult`'s and is not wrapped in `Verify` makes no caption, so the QA review cannot count it as evidence.
- No Chromium for the rendering. The test keeps its result, and the scope warns `<test>: the terminal recording failed.` with the exception. Install the browsers of the pinned Playwright.
- The sign-in a run needs first. It is not recorded, so a recording starts with the test's own commands.

**Reference.** [Recording mode](../readme.md#recording-mode), "Terminal recordings", and [Record a test](../../../../Platform/Cli.AutomationTests/automation-tests.md#record-a-test) in the CLI suite.

## The input and output models

**The problem.** A video shows what a test did, and its timeline what the test checked. Neither says what the product answered in a form a tool can compare: which rows a grid had, what `sform` printed. A reviewer of a pull request would have to watch two videos side by side to see what a change did.

**The concept.** Each attempt of a test writes two files into its artifacts, in every run with the default settings and always in recording mode:

- **`input.json`**, what the test was given: the test and its cases, the variant's model as its file declares it (its resource, method, name, hash and value, with the placeholders as written; `null` without JSON models), each placeholder with the value it took, and the facts of the run: its id, the session's seed and the test's, the profile, the target, the leased user's fingerprint and the names of the target.
- **`output.json`**, what the product answered: the test, its layout (`desktop`, `phone`, or `null` without a page), its outcome, and its steps. Step 0 is the preparation before the first step, then each step with its number in the case, its title and its observations by name.

What is observed:

- **Each run of `sform`**, in the CLI suite and in the journeys by itself: the kind `command`, named by its command line, with its exit code and its two streams, or the screen of a run in a terminal. Of the runs that repeat one another, such as the reads of a poll or a run again after a renewed session, only the last.
- **Each call of an HTTP client of the scope** (`TestScope.CreateHttpClient`), such as the journeys' reads of the API: the kind `http`, named by the method and the path below the base address, with the status, the content type and the body, or `mcp` for a call of an MCP server, named by its JSON-RPC method and tool, with its `result` or `rpcError`. It keeps no header value but the answer's content type, no query and no request body ([13, Calls of the API as observations](13-journeys.md#calls-of-the-api-as-observations)).
- **The page at the end of each step**, with `Output:AriaSnapshots` on: `page`, the ARIA snapshot of `Output:AriaRoot`, and `url`, the page's path. The admin suite's `recording` profile turns it on.
- **What a test observes itself**: `Observe(name, value)`, a value as JSON, and `ObserveAsync(name, locator)`, the ARIA snapshot of a locator. The admin suite's case 18 ends its step 6 with `await ObserveAsync("annotations", items)`, the grid, or the list on a phone.

An observation is evidence and never a check: nothing asserts it, and a changed output never fails a test. Each text is redacted, then normalized: the placeholders ([05, Generated names in the output](05-test-data.md#generated-names-in-the-output)), `<time>`, `<guid>`, and the suite's patterns of `Output:Normalize`, such as the timer of a toast. Long texts are cut to `Output:MaxLines` lines and `Output:MaxValueLength` characters. A published set carries both files as `.input.json` and `.output.json`, and the player shows them in its Model tab.

**Example.** A step of the output model:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Models/OutputStep.cs#OutputStep -->
```csharp
public sealed record OutputStep(int Index, int? CaseStep, string Title, JsonObject Observations);
```

How a test observes a locator, a member of `AutomationTest`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/AutomationTest.cs#AutomationTest.ObserveAsync -->
```csharp
protected Task ObserveAsync(string name, ILocator locator)
{
    return Scope.Output.ObserveAsync(name, locator);
}
```

**What goes wrong.**

- A locator given to `Observe`: `An ILocator is observed by its ARIA snapshot: use ObserveAsync.` A task: `A task is no value: await it, then observe its result.` Both throw also with `Output:Enabled` off, so the test behaves the same in every profile.
- A locator that matches nothing, or a snapshot that takes more than 2 s. The observation has an `error`, `InvalidOperationException: the locator matches no element.` or `TimeoutException: the snapshot took more than 2 s.`, and the test goes on.
- A value that changes in every run, such as a timer on the page or the number of days until a date. Every diff shows it, unless the diff's own rules leave it out, as they do with dates, random ids and toasts. Name it with `Placeholders.Set` when the test made it, else add a pattern to the suite's `Output:Normalize`.
- A page longer than `Output:MaxLines`. Its end is cut and counted in `truncated`, so two pages that differ only after the cut differ only in `$.truncated`. At 500 lines the admin suite's measurement saw three such changes, and its profile keeps 1,500.
- An observation after the end of the test's steps. It is ignored with a warning: `an observation after the end of the test's steps is ignored (does the test go on after its end?).`
- A text attached as `output.json` or `input.json`. `AttachTextAsync` refuses the names: `The scope writes output.json itself (the input and output models); attach the text under another name.`

**Reference.** [Input and output models](../readme.md#input-and-output-models) and the [`Output`](../readme.md#output) settings in the reference.

## Recording sets and their names

**The problem.** A recording is several files. A test management system, a store, the recording player and the freshness check all have to know which files belong together, which case and commit they are of, and whether the set is complete.

**The concept.** A published recording is a set. Every publisher and every store names it the same way, with `RecordingSetName` and `RecordingSetFiles`:

- The base name is `case-<id>-<yyyyMMdd>-<commit7>`: the case id, the day, and the first 7 characters of the commit.
- Each file adds its suffix: `.vtt`, `.chapters.vtt`, `.srt`, `.timeline.json`, `.input.json`, `.output.json`, `.cast`, `.log`, `.review.json` and `.webm`. The video and the captions share the base name, so a desktop player loads the captions next to the video.
- A variant of JSON models adds its `$name` after the commit, with `_` for its `-`, as in `case-491-20261219-3a6b6db-type`. Every variant has it, also the only variant of its case, so the name depends on the test alone. Two variants that link one case have a set each. A set of a test without a variant, and every set published before the variants were in the name, keeps the name without it.
- A case id may contain `-`, as in `case-SCH-TYP-06-20261219-3a6b6db`, so a name is read from its end.
- The video is written last. A set whose video is there is complete.

**Example.** The base name:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/RecordingSetName.cs#RecordingSetName.BaseName -->
```csharp
public string BaseName => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{CaseId}-{Date:yyyyMMdd}-{Commit}{VariantPart}");
```

And the order of writing, the video last:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/RecordingSetFiles.cs#RecordingSetFiles.All -->
```csharp
public static IReadOnlyList<RecordingSetFileKind> All { get; } = [Captions, Chapters, Srt, Timeline, Input, Output, TerminalCast, TerminalLog, Review, Video];
```

**What goes wrong.**

- A second recording of the same case and variant on the same day and commit. It is not published again, because a set with its video is there already. `recordings.jsonl` says `alreadyPublished`. Commit, push and record again to get a new set. The rows of `[Arguments]`, a `[Repeat]`, two tests that link one case and one test on two layouts have no variant, so they still share one set ([Limits](../readme.md#limits)).
- A commit that cannot name a set, such as one whose first 7 characters hold a `+`. The publication fails: `'<commit>' cannot name a recording set: its first 7 characters must be letters, digits or '_'.`
- A case id with a space or another sign: `'<id>' cannot name a recording set: a case id is letters, digits, '.', '_' and '-', and starts and ends with a letter or a digit.`

**Reference.** [Recording mode](../readme.md#recording-mode), "A published set".

## Publishing

**The problem.** A recording in a run folder helps the person who made it. QA and reviewers look at the case, so the recording has to reach the case, named by the commit it shows.

**The concept.** With `Recording:Publish`, the scope hands the files of each recording of a test that passed to every test management provider that publishes recordings and whose `Reporting:<System>` section is configured ([07 Cases and test management](07-cases-and-test-management.md) is the home of the providers):

- Testiny attaches the set to each Testiny case of the test. Its API key cannot delete an attachment, so a case keeps every set it got, and the newest one is the reference. For the same reason a file is never sent again blindly: when an upload gets no answer, the publisher looks the file up by its name, and sends it again only when it did not arrive.
- Repository mode puts the set into the recording store, under the case's own id ([Repository mode](07-cases-and-test-management.md#repository-mode)).

Publishing needs `Recording:Commit`, the commit the recordings are of; the recording script and the workflows set it. The upload runs after the scope released its browser and user. Each set a publisher published is a line of the run's `recordings.jsonl`: the test, its `variant` (`null` without one), the system, the case, the title, the files, `alreadyPublished` and `error`. The title of a variant's set names it, as in `Recording 2026-12-21 3a6b6db (type)`. Tools read the sets back through a recording source (`ITestRecordingSource`) of the same system.

```mermaid
flowchart LR
    Test["A recorded test<br/>that passed"] --> Set["The set<br/>case-&lt;id&gt;-&lt;day&gt;-&lt;commit7&gt;[-&lt;variant&gt;]"]
    Set --> Testiny["Testiny<br/>attachments of the case"]
    Set --> Store["Repository mode<br/>the recording store"]
    Set --> Log["recordings.jsonl<br/>of the run"]
    Testiny --> Readers["The recording player<br/>and the freshness check"]
    Store --> Readers
```

**Example.** The contract of a publisher. A provider's `System` is the system of the case ids it publishes to:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/ITestRecordingPublisher.cs#ITestRecordingPublisher -->
```csharp
public interface ITestRecordingPublisher
{
    // The system of the case ids, as in TestCaseLink.System and Reporting:<System>.
    string System { get; }

    Task<IReadOnlyList<RecordingPublication>> PublishAsync(RecordingSubmission submission, CancellationToken cancellationToken = default);
}
```

**What goes wrong.**

- Publishing without a commit. The settings refuse it: `Recording:Publish needs Recording:Commit, the commit the recordings are of (the recording script sets it).`
- Publishing without a system that keeps recordings. The session does not start: `Recording:Publish needs a system that keeps recordings: configure Reporting:<System> (e.g. Reporting:Testiny with its ProjectId and ApiKey) of a test management provider that publishes recordings.`
- An upload that fails. The test keeps its result, the other cases stay published, and the scope warns: `<test>: publishing the recording to Testiny case <id> failed: <error>`. The line in `recordings.jsonl` has the `error`. For Testiny it names the file and what is known of it after up to three attempts, such as `<file>: the file did not arrive in 3 attempts: …`; the set has no video then, so it is not complete. When the publisher could not even ask which files are there, nothing was uploaded: `looking for the files of the set failed after 3 attempts: …`. Either way, record the test again from a newer commit or on another day, which makes a full set of its own. On the same day and commit only the files that the set lacks are uploaded, so the set would mix two recordings.

**Reference.** [Recording mode](../readme.md#recording-mode), "Publishing", and [Test management](../readme.md#test-management).

## Recording stores: folder and Azure Blob

**The problem.** Not every suite keeps its recordings in a test management system. Repository mode has its cases as files and needs a place for the sets that is not a system's attachments. That place must never lose or replace a published set.

**The concept.** A recording store is `IRecordingStore`, configured in `Recording:Store`. It has two rules: a file is never overwritten, and there are no deletes. Retention is the store's own business, such as a lifecycle rule of a container. There are two kinds:

- `Folder` is built in: `Recording:Store:Folder:Path`, relative to the test assembly's directory.
- `AzureBlob` comes from the package `42.Testing.UI.Automation.Storage.AzureBlob`. A suite registers its provider in `IUiAutomationSetup.RecordingStoreProviders`. It signs in with `DefaultAzureCredential`, a SAS, or a connection string, and puts each blob with `If-None-Match: *`. It never creates the container.

The set of a case is `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, under `Recording:Store:Prefix`, and the set of a variant `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>-<variant>.<suffix>`. The store is checked and made whenever the `Recording:Store` section exists, also outside the recording mode, because repository mode reads it too.

**Example.** The contract:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/IRecordingStore.cs#IRecordingStore -->
```csharp
public interface IRecordingStore
{
    // The kind of Recording:Store:Kind, e.g. Folder or AzureBlob.
    string Kind { get; }

    // The files whose path starts with prefix, e.g. "SCH-TYP-06/" or "SCH-TYP-06/case-", by path; every file for "".
    Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default);

    // Throws RecordingStoreConflictException when the path exists: a file is never overwritten.
    Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default);

    // The content of a file; the caller disposes it. Throws FileNotFoundException for a path the store does not have.
    Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default);
}
```

The CLI suite's `recording` profile keeps its sets in a folder next to the run's artifacts:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.recording.json#$.Recording.Store -->
```json
{
  "Kind": "Folder",
  "Folder": {
    "Path": "TestResults/recordings"
  }
}
```

It registers the Azure Blob store too, for a run of its own with `UITESTS_Recording__Store__Kind=AzureBlob`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliAutomationSetup.cs#CliAutomationSetup.RecordingStoreProviders -->
```csharp
public IReadOnlyList<IRecordingStoreProvider> RecordingStoreProviders { get; } = [AzureBlobRecordingStoreProvider.Instance];
```

**What goes wrong.**

- `AzureBlob` in a suite that does not register it, such as the admin suite: `Recording:Store:Kind 'AzureBlob' names no recording store; use one of: Folder. AzureBlob needs the store provider of the package 42.Testing.UI.Automation.Storage.AzureBlob in IUiAutomationSetup.RecordingStoreProviders.`
- A folder store without its path: `Recording:Store:Folder:Path is required by Recording:Store:Kind Folder: the folder of the recordings, relative to the directory of the test assembly.`
- A file that is there already: `The recording store has <path> already; a file of a store is never overwritten.` The publisher skips a complete set before it gets there, and completes a set without its video.
- A connection string in a committed file. It is a secret: put it in the user secrets or `UITESTS_Recording__Store__AzureBlob__ConnectionString` only.

**Reference.** [The recording store](../readme.md#the-recording-store), and [Repository mode](../../../../Platform/Cli.AutomationTests/automation-tests.md#repository-mode) of the CLI suite.

## The player and its helper

**The problem.** A browser shows captions only in a page that pairs `<video>` with `<track>`, and it shows no menu for chapters. The timeline and the review are JSON. A reader needs one place that plays the video with its narration, next to the case's steps.

**The concept.** The recording player is a static page on the docs site, [42for.net/tools/recording-player](https://42for.net/tools/recording-player/) ([its files](../../../../42for.net/public/tools/recording-player/index.html)). Drop the files of one set on it, the files of a test's artifacts folder, or a whole run folder:

- It plays the video with its captions.
- Next to the video it lists the steps from `timeline.json`, each with its time, the case's expected result and its verifications. A click seeks the video, and `N` and `P` move between steps.
- A terminal recording's `.log` shows in a **Log** tab, and the QA review in a **Review** tab.
- The input and output models show in a **Model** tab, when the set has them: the variant's model as declared with its resource and hash, the placeholders with their values, the facts of the run, then each step with its observations, each a fold. A step's title seeks the video. A set without steps opens on this tab, and every value is shown as text.
- The files stay in the browser. The page connects nowhere.

**Compare two recordings.** The player also shows two recordings of one case next to each other: the button **Compare with an older recording**, a link, or the files of two sets dropped together. It pairs the steps by what they do, not by their numbers, and marks each as same, changed, new, removed or moved. For the chosen step it shows the changed title and expected result, the actions and checks that differ, the changed lines of the output, and the two pictures at its end with the share that differs. Both videos play by one clock, so each step starts on both at the same time. `J` and `K` go to the next and the previous change. What differs in every run, such as generated names, is not counted.

**Links.** The address names what is open, so a pull request can link to it. **Copy link** copies the whole form:

```text
#<project>/<case>                                    the newest recording of a case
#<project>/<case>/<set>[/<step>]                     one recording, at a step
#<project>/<case>/compare/<newer>/<older>[/<step>]   two recordings, compared
```

`<project>` is the Testiny project's key, or `~` for a recording store. Only the helper below reaches a recording: the public page names the command to start it and opens the same link there.

The helper `tools/recording-player-server.mjs` in `docs/42for.net` serves the same page on `http://localhost:4180/tools/recording-player/`, with a panel that finds a case and opens its recordings from one source: Testiny, a folder store or an Azure Blob store. The panel lists each set by its day, commit and variant, as in `2026-12-21 · 3a6b6db · type`, and an opened set names its test with the variant, `SchemaRestoreTests.Schema_Restore(type)`. The keys stay in the helper; the page never sees them. It listens on `127.0.0.1` only and needs Node 22 or later.

**Example.** The helper's three sources:

```bash
cd docs/42for.net
npm run player                                                        # Testiny: TESTINY_API_KEY, or the user secrets of the admin suite
npm run player -- --project <id>[,<id>…]                              # Testiny, with a key that may not read every project of the account
npm run player -- --store folder:<path> [--prefix <prefix>]           # a folder store
npm run player -- --store blob:<container URL> [--prefix <prefix>]    # an Azure Blob container: RECORDINGS_SAS, or az account get-access-token
```

**What goes wrong.**

- No Testiny key: `No Testiny API key: set TESTINY_API_KEY, or Reporting:Testiny:ApiKey in the user secrets of --secrets-project.`
- A Testiny key that may not read every project of the account. Testiny refuses it the list of projects, so the panel offers only the projects that the helper was told of: with `--project` or `TESTINY_PROJECT_ID`, or else `Reporting:Testiny:ProjectId` of the suite. When the key can read none of them, the panel says so in place of its search: `The Testiny key may not list the projects, and …. Give the key the right to read projects, or start the helper with --project <id>, a project that the key may read.`
- An option that the helper never got. Some versions of npm in PowerShell take the `--` away and pass on only the option's value, so the helper stops: `An argument belongs to no option. …`. Quote the separator: `npm run player '--' --project <id>`.
- A folder that is not there. The path is relative to the directory the command runs in, and `npm run player` keeps it: `The folder of --store, <path>, is not there.`
- A source in another form: `--store takes folder:<path> or blob:<container URL>.` A container URL takes no query, so a SAS is never on a command line.
- A set without its video, in a store or on a case. The panel lists it with `no video` after the number of its files, and it opens with its steps alone. A link that names no set opens the newest one with a video and steps.
- A comparison against the wrong recording. The page takes the newest older one of another commit and another pull request, and says what speaks against it when there is none. Choose another in the select of that side.
- A step with "no settled picture". Its page still moved when the next step began, or it ended white, so its picture is not compared. Its texts are.
- Two recordings without their models, from before 2026-12-20. Their steps, transcripts and pictures are compared, and the page says that the output is not.
- A browser that does not play WebM with VP8. Use Chrome, Edge, Firefox, or Safari 15 and later.

**Reference.** [Recording mode](../readme.md#recording-mode), "Watching", and [Comparing two recordings](../readme.md#comparing-two-recordings).

## The recording selector, the freshness check and `Record-Tests.ps1`

**The problem.** A pull request that changes a test makes its published recording old. Recording every test after each change is slow, and a recording made on a developer's machine looks different from one made in CI. Nobody remembers which tests need a new recording.

**The concept.** The admin suite has three tools for it:

- **`RecordingSelector`** picks the tests to record. It reads the folders of `RecordingSelector.SourceFolders`: the admin suite, `UI.Admin.Automation` (the page objects, the data and the sign-in of the admin UI) and `Automation.Shared`. `Changed`, the default, compares the declarations of these sources with those of the merge base with `origin/main`, committed work or not. It takes two groups of tests:
  - the tests that changed: a test method, a variant of the JSON models or its model, with the reasons `new test`, `new variant`, `test changed` and `model changed`, and the tests whose class has a changed header (`uses <Class>`) or helper (`uses <Class>.<member>`);
  - the tests that use changed code: a page object of `UI.Admin.Automation`, a helper or a step of `Automation.Shared` that they reach. A graph of bound symbols finds them (Roslyn's semantic model over the same sources), so a call through a helper or a base class counts. Their reason names the code: `uses AuthKitHostedPage.EnterCredentialsAsync`.

  A comment, the layout, the line ends of a literal, an access modifier and a move to another folder or namespace change no declaration, so they select nothing. A changed declaration that no test with a case reaches is listed as `unused`. A skipped variant (`$skip`) is never selected. `All`, `Cases` and `Area` select by the source as it is. The explicit test `RecordingSelectionUpdate` (`[Explicit]`: it runs only when a `--treenode-filter` names it, [07, Case files](07-cases-and-test-management.md#case-files)) writes the selection, `recording-selection.json`, which `Recording:Tests` names, and `recording-needs.json`: the case system, the systems that publish, and the recording store. An entry of the selection has the test, its `variant` and `shared` (true for a test that only uses changed code). A test that is not in the selection is skipped as not selected.
- **`Record-Tests.ps1`** runs the routine. It checks a clean, pushed commit before it publishes. It selects the tests and says how many of each group it found: `12 test(s) to record: 3 changed, 9 use changed code.` It builds the admin UI's mock and the tests in Playwright's Linux images with Docker, records them with `mock,recording`, reviews and publishes each recording, and prints a Markdown table of the cases for the pull request's description, one row per test, variant and case, with the output of each against its base ([The output diff](#the-output-diff)). `-Preview` records without publishing. `-DirectOnly` leaves out the tests that only use changed code; the pipeline `Platform.UI.Admin.Recordings` records them after the merge.
- **`RecordingFreshnessCheck`** runs on a pull request (`Platform.UI.Admin.Recordings-check`). For each selected test it reads the newest complete set of the test's case and variant through the case system's recording source, and compares the test's source hash with the `sourceHash` of that set's timeline. For a test that uses changed code it also asks git whether the code the test reaches differs between the set's commit and the working tree. It compares contents, not the order of commits, so a change that was taken back makes no recording old. A missing or older recording is a warning, never a failure. The tests that only use changed code share one warning.

**The routine of a pull request** that adds or changes a test, or a page object or shared code that tests use: narrate the test, commit and push after the last change, run the script, and put its table in the description.

**Shared steps and fixtures.** The step that creates a disposable project is in `Automation.Shared`, `OrganizationSteps.CreateDisposableProjectAsync` ([12](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes)). The graph follows each test's call of the helper `PlatformTest.CreateDisposableProjectAsync` into it. So a change of `OrganizationSteps.cs` selects the 54 tests that call the helper, each as `shared` with the reason `uses OrganizationSteps.CreateDisposableProjectAsync`, and no other test. That is more than `-MaxTests`, and `-DirectOnly` selects none of them: the pull request records a few with `-Selection Cases`, and the pipeline `Platform.UI.Admin.Recordings` with the selection `changed` records the rest after the merge. Until then the freshness check warns about them in its shared warning. A shared fixture needs no code of its own here: the graph leads from a type to the members that the framework calls, so a test that reads the property of a fixture reaches its `SetUpAsync`. The admin suite has no fixture yet, and the CLI suite has no selector.

**Example.** The freshness check of one case:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/RecordingFreshness.cs#RecordingFreshness.CheckAsync -->
```csharp
public static async Task<string?> CheckAsync(
    ITestRecordingSource recordings,
    string caseId,
    RecordingSelector.SelectedTest selected,
    Func<string, IReadOnlySet<string>?> changedSince,
    CancellationToken cancellationToken = default)
{
    ArgumentNullException.ThrowIfNull(recordings);
    ArgumentException.ThrowIfNullOrWhiteSpace(caseId);
    ArgumentNullException.ThrowIfNull(selected);
    ArgumentNullException.ThrowIfNull(changedSince);

    var test = selected.Test;
    var sets = await recordings.ListAsync(caseId, cancellationToken);
    var newest = sets
        .Where(set => set.Complete && string.Equals(set.Variant, test.Variant, StringComparison.Ordinal))
        .Select(set => (Set: set, Timeline: set.Find(RecordingSetFiles.Timeline)))
        .FirstOrDefault(item => item.Timeline is not null);
    if (newest.Timeline is not { } timeline)
    {
        return test.Variant is null
            ? $"{recordings.System} case {caseId} has no complete recording yet."
            : $"{recordings.System} case {caseId} has no complete recording of the variant {test.Variant} yet.";
    }

    await using var content = await recordings.OpenAsync(timeline, cancellationToken);
    using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
    var recorded = document.RootElement is { ValueKind: JsonValueKind.Object } root
        && root.TryGetProperty("test", out var recordedTest) && recordedTest.ValueKind == JsonValueKind.Object
        && recordedTest.TryGetProperty("sourceHash", out var hash) && hash.ValueKind == JsonValueKind.String
            ? hash.GetString()
            : null;
    var where = $"The newest recording of {recordings.System} case {caseId} ({timeline.Name})";
    if (recorded != test.SourceHash)
    {
        return $"{where} is of an older version of the test.";
    }

    if (selected.Members.Count == 0)
    {
        return null;
    }

    // The contents at the set's commit, not the order of commits: a change taken back again makes no recording old.
    if (changedSince(newest.Set.Commit) is not { } changed)
    {
        return $"{where} is of commit {newest.Set.Commit}, which is not in this repository, so it may show older code.";
    }

    var newer = selected.Members.Where(changed.Contains).ToList();
    return newer.Count == 0 ? null : $"{where} is older than the change of {Names(newer, ShownMembers)}.";
}
```

The script's usual runs:

```bash
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview                       # record, do not publish
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1                                # record and publish the changed tests
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Selection Cases -Cases 2,18
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -DirectOnly                    # only the tests that changed
```

**What goes wrong.**

- Uncommitted work when publishing: `Commit the work first: a published recording names its commit, which must hold the test as it was recorded.`
- A wide selection: `<n> tests are more than -MaxTests 25; record them with -Force, or narrow the selection (-Selection Cases or Area).` For `Changed` the message has both numbers, and names `-DirectOnly` when both groups have tests and the changed ones fit: `120 tests are more than -MaxTests 25: 3 changed, 117 use changed code. Record the 3 with -DirectOnly, all of them with -Force, or others with -Selection Cases or Area.`
- Tests left out by `-DirectOnly`. Below the table: ``-DirectOnly left out <n> test(s) that only use changed code. Record them after the merge with the pipeline Platform.UI.Admin.Recordings: selection `changed`, base the commit of `main` before the merge.``
- Changed code that no recorded test uses: `Changed, but no recorded test uses: <declarations>.` Nothing to record for it.
- A run on this machine: `A run outside the Playwright image (-NoContainer) records a preview only: it does not publish.`
- An old recording on a pull request. The check annotates the test: `The newest recording of Testiny case <id> (<timeline file>) is of an older version of the test. Record it: pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1`
- No recording of a variant: `Testiny case <id> has no complete recording of the variant <name> yet.`
- A recording older than a change of the code a test uses: `The newest recording of Testiny case <id> (<timeline file>) is older than the change of App.WaitForReadyAsync.` The tests that only use changed code share one annotation without a file: `<n> tests use changed code (<declarations>), and their newest recordings do not show it: <up to 10 tests>, and <n> more. Record them: …`
- A recording of a commit git does not know, such as one of a merged pull request, whose merge rebased it: `… is of commit 1a2b3c4, which is not in this repository, so it may show older code.` Record the test again.
- A name the source graph cannot bind, such as a type without its using. The selection takes every declaration of that name, and `SourceGraphTests` fails with the line to fix or the global using to add.
- A change that no test change triggers, such as a new style of the UI. The selector does not see it. Run the pipeline `Platform.UI.Admin.Recordings` by hand from `main` with the selection `all`.

**Reference.** [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) in the admin suite, and the script itself, [`Record-Tests.ps1`](../../../../../src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1).

## The output diff

**The problem.** The output of one run says little alone. A reviewer wants to know what a change did to the product's answers: which step now shows another row or prints another line.

**The concept.** The output diff compares the `output.json` of each test that passed with its **base**: the newest published set of the same case and variant, with an output model of the same layout, whose commit is in the history of the commit where the branch starts. So a pull request's first recording is never the base of its second. `GitCommitAncestry` asks git, `git merge-base --is-ancestor` and then `git cherry`, because pull requests are merged by rebase and a published set's commit has another id on `main`. When `git cherry` finds no copy, because a line next to the change is another one by now, it looks for a commit with the same author, date and subject that changes the same lines. Git must know that commit, so `Record-Tests.ps1` and the CLI suite's workflow first fetch the heads of the pull requests, which the remote keeps after a merge. Each test gets a status:

- `same`: the base has the same output;
- `changed`: the steps and observations that differ, each with its path, the lines that went and came, and the lines around them;
- `new`: no base, such as a test without a recording yet, or with recordings from before the models;
- `unread` (shown as "not compared"): what could not be read, such as the recordings without the case system's key.

Each suite has the explicit test `OutputDiffUpdate`, which writes `output-diff.json` and `output-diff.md` from the variables `OUTPUT_DIFF_ARTIFACTS`, `OUTPUT_DIFF_HEAD` and `OUTPUT_DIFF_OUTPUT`. `OUTPUT_DIFF_SINCE` is the commit where the branch starts, and `OUTPUT_DIFF_BASE` an artifacts folder of another run as the base, in place of the published sets. `Record-Tests.ps1` runs it after the publishing and adds a column **Output** to its table (`same`, `1 change`, `<n> changes`, `new`, `not compared`, each with `(see note)` when there is one), and below the table the notes and, when a test changed, the section **Changes of the output**. The CLI suite's workflow adds `### Changes of the output` to the job summary of a run with `record`. The diff never fails a run.

**The rules.** The diff compares the two recordings as the player does, by the same rules ([Comparing two recordings](../readme.md#comparing-two-recordings)):

- Steps pair by what they do, so a step put into a test is one change, and the steps after it are none.
- Generated names, ids and the target's own names are taken out before the texts are compared.
- A change of a page that stays there is told once, at its first step, with the later steps that show it again.
- A toast, and generated names in another order, are shown in the player and not counted.

**Example.** One change of a pull request in the admin UI: the page of the secrets policy now ticks a checkbox by default, and six steps of the test show that page.

````markdown
**Step 1**, also in steps 3 to 7 · `page` · `$.aria`

```diff
    - checkbox "ClientCredentials"
    - text: ClientCredentials
    - paragraph: Client ID and secret of the identity provider, exchanged for a short-lived token.
-   - checkbox "Federated"
+   - checkbox "Federated" [checked]
    - text: Federated
```
````

`output-diff.md` begins with the counts, such as `12 outputs compared: 10 same, 2 changed. 3 new (no base), 1 not compared, 2 left out (test did not pass).` It says `No test's output changed.` only when every output was compared and is the same, so not when a test failed. Then it lists the outputs that were not compared, with the reason, the new ones with a note (the case has recordings but none is a base, or the test links no case), and the compared ones with a note. Each changed test is a fold with its variant, its case, its layout and its count, `AnnotationCatalogTests.AnnotationTree_Perspectives_ShowEveryPath (one-unit-of-execution) · case 113 · desktop · 1 change`, then its base and its changes.

**What goes wrong.**

- No key of the case system. Every test is `not compared`, and the table's Output column says so. The script reads the key from the user secrets, or from `UITESTS_Reporting__Testiny__ApiKey`.
- A test with recordings from before the models. Its sets have no output model, so it is `new` until a newer set is published.
- A set of unknown history: git does not know its commit. A merge rebases a pull request's commits and deletes the branch, so a clone knows them only after `git fetch --no-tags origin '+refs/pull/*/head:refs/output-diff/pull/*'`, which the script and the workflow run; a commit that a force push replaced stays unknown. (In a shallow clone, whose history ends early, an older commit is no ancestor even when git knows it, so the workflows fetch the whole history.) Such a set is the base only when no set is known to be on the branch's history, with the note `the base is not known to be on this branch's history`. When an older set is, that one is the base, and its note names the newer one: `the newer set … was passed over: its commit is not known to be on this branch's history`. The diff may then list changes of pull requests that are already merged.
- `WARNING: The heads of the pull requests were not fetched, …`. The clone has no remote `origin`, or no network. The diff runs all the same, with more sets of unknown history.
- `the steps are paired by their numbers: …`. A note: one side has no timeline, or one without steps, such as a test that was not narrated yet. A step put into the case then makes each later step look changed. Record the case again.
- A missing variable. The test fails with its name: `OUTPUT_DIFF_HEAD is not set: it is the commit of the run.`

**Reference.** [The output diff](../readme.md#the-output-diff) in the reference.

## The QA review with Claude

**The problem.** A recording shows what a test checked. Whether those checks back each promise of the case is still a question for a person, step by step. Across hundreds of cases nobody answers it.

**The concept.** With `Recording:Review:Enabled`, each recording of a test that passed gets `review.json`, published with its set. It answers, for every step of each linked case: do the recording's verifications back what the step promises? Two parts answer it:

- **The checks**, without a model (`RecordingReviewBuilder`). A case step the test does not narrate is `not-narrated`. A narrated step without a verification is `uncovered`. A step whose expected result is empty is `no-expectation`. A reviewer cannot change these verdicts.
- **The reviewer** judges the rest. It comes from a provider in the setup's `RecordingReviewerProviders`. `42.Testing.UI.Automation.Review.Anthropic` reviews with Claude (`claude-sonnet-5-5` by default, `Recording:Review:Anthropic:ApiKey`). It answers per step `covered`, `partial`, `uncovered` or `no-expectation`, with the verifications that back it (`evidence`) and what nothing checks (`gaps`). Only verifications are evidence, never an action.

The run's `reviews.jsonl` has one line per case. The recording script builds its Review column and its list of gaps from it. A gap is a finding for QA, not a failure: the review never fails a test or stops publishing.

**Example.** The admin suite registers Claude:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs#PlatformAutomationSetup.RecordingReviewerProviders -->
```csharp
public IReadOnlyList<IRecordingReviewerProvider> RecordingReviewerProviders { get; } = [new AnthropicRecordingReviewerProvider()];
```

The verdicts that count as a gap:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/Review/StepVerdicts.cs#StepVerdicts.IsGap -->
```csharp
public static bool IsGap(string verdict)
{
    return verdict is Partial or Uncovered or NotNarrated;
}
```

**What goes wrong.**

- No Claude key. The reviews have the checks only, and the session says why: `The QA reviews of the recordings have the checks only. No reviewer: Recording:Review:Anthropic:ApiKey is not set (the Claude API key: the user secrets, or UITESTS_Recording__Review__Anthropic__ApiKey).` The script warns too: `No Claude API key (Recording:Review:Anthropic:ApiKey): the QA reviews have the checks only.`
- A call that fails, such as a timeout. That case's review has the checks and the `error`: `Anthropic did not review case <id>: <message>`.
- A promise about a value that only an action touches, such as a URL the test opens. The reviewer marks it `partial` or `uncovered`: a promise about a value needs a verification of that value. Close the gap with a verification when the promise matters.

**Reference.** [Recording mode](../readme.md#recording-mode), "QA review"; the plan was [AI QA Review of Recordings](../specs/2026-12-04%20AI%20QA%20Review%20of%20Recordings.md).

## Try it

Run the narration checks of the admin suite. They need nothing, no target and no secret:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Narration]"
```

Record the real `sform` without a target. The explicit test `TerminalRecordingDemo`, which runs only when the filter names it, records its version, its help and a mistyped command. It needs the Chromium of the pinned Playwright, and nothing else:

```bash
RECORDING_DEMO_OUTPUT=.recordings/cli-demo dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/TerminalRecordingDemo/*"
```

Drop the files it wrote on [the recording player](https://42for.net/tools/recording-player/), and step through the captions and the log.

Record one test of the admin suite as a preview. It needs Docker; the Testiny key in the user secrets is optional and adds the case's expected results:

```bash
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview -Selection Cases -Cases 1
```

The run folder is `.recordings/<time>/`, with the selection, `recording-needs.json`, the artifacts with the video, `report.md` and the output diff.

Compare the outputs of two previews without a case system. Record case 18 once, then again with the first run's artifacts as the base:

```bash
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview -Selection Cases -Cases 18
OUTPUT_DIFF_BASE=.recordings/<time of the first run>/artifacts pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview -Selection Cases -Cases 18
```

The second table says `same` in its Output column, or the count of changes, and `output-diff.md` of its run folder shows them.

## Where to go next

- [10 Scenario models](10-scenario-models.md): one method for a family of cases, where each variant's recording goes to its own case.
- [14 Validating changes with tHolistic](14-validating-changes.md#recordings-and-reviews-as-evidence): the recordings and their reviews as the evidence of a change.
- [14 Validating changes with tHolistic](14-validating-changes.md#reading-the-output-diff-of-a-pull-request): how to read the output diff of a pull request.
- [16 Troubleshooting](16-troubleshooting.md), and the reference's [Recording mode](../readme.md#recording-mode).
