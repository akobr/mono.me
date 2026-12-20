# Input and Output Models of a Test

> **Status:** plan, before implementation. It details decisions 11 and 12 of the [tHolistic plan](../tholistic-plan.md#decisions), taken on 2026-12-20. They are not a phase of the [roadmap](../tholistic-plan.md#roadmap) yet; [Where it goes](#13-where-it-goes-in-the-roadmap) proposes a place. Linear [424-433](https://linear.app/424fun/issue/424-433) tracks them, together with Phases 4 to 6. The spec's own choices were reviewed and decided on 2026-12-20 ([Decisions](#decisions)). The [investigation of tHolistic beyond .NET](../tholistic-languages.md) and its [contract sketch](../tholistic-contract.md) already take the two models as artifact kinds.

## Problem

A test of the suites is hard to read as a whole, and a run keeps little of what the product answered.

1. **A test's definition is spread out.**
   - Its variants are in the JSON models (Phase 1), but its data is in code.
   - Its generated keys exist only at run time.

   The pilot shows it: `SchemaRestoreTests.json` gives each variant one value, `kind`. The record `SchemaTarget` (`src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.cs:79`) maps that kind to the annotations to create, the schema's address and the annotation that gets the configuration. The two schema versions come from `SchemaChecks`, and the configuration `a=1` is an argument in the code. To see what one variant does, a reader follows three files and a switch.
2. **A run does not keep what it ran with.** The keys of `CliData` carry the run's id and come from the seed, so they differ in every run. The disposable project is a report property, and the seed is in the session's log. No file says: this attempt ran with this model, these keys, this project, on this target.
3. **A run does not keep what the product answered.**
   - What it keeps: the outcome, the video, the timeline (the captions of its checks) and the terminal's log as text.
   - What it loses: anything the checks allow. An extra line in an output, a new column in a grid, a reworded warning, a changed order: none of these fails a test, and none is kept as data.

   The comparison of recordings (`spike/recording-player/compare`) shows *that* pixels changed, not *what* changed. With changes coming at AI speed, a reviewer needs a cheap, readable record of each step's behaviour that compares across commits.

## Current State

- **The JSON models (Phase 1).**
  - `ScenarioModels.Find` (`src/Libraries/Testing/UI.Automation.Runtime/src/Scenarios/ScenarioModels.cs:27`) reads `<Class>.json`, embedded next to the class.
  - The parser (`ScenarioModelParser.cs`) knows the descriptors `$name`, `$case`, `$labels` and `$skip` (lines 16–19). It reads a method's value as an array of variants (`ReadMethod`, line 131), each variant as an object (`ReadVariant`, line 162), and takes the keys without `$` as its model (`ModelOf`, line 113).
  - `ScenarioVariant.Bind` binds the model strictly to the test's record: no unknown key, required parameters, enums as names.
  - `JsonModels.Read` (`src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/JsonModels.cs:21`) makes one `TestDataRow<T>` per variant.
  - `TestIdentityFactory.FindVariant` (`TestIdentityFactory.cs:139`) finds a test's variant again when its identity is built.
  - TUnit calls the data source once per process and passes the same instance to every attempt, so a model must not change ([guide, chapter 10](../guide/10-scenario-models.md)).
- **Generated data.**
  - `SeededData` (`src/Libraries/Testing/UI.Automation.Runtime/src/Data/SeededData.cs`) gives each test a `Random` and a `Faker` from the session's seed.
  - The CLI suite's `CliData` (`src/Platform/Cli.AutomationTests/src/Data/CliData.cs:6-15`) builds names such as `rst.cli-20261108-142233-k3x9-1f2e-dolor-amet`: the run's id, 4 hex digits and words from the seed (`ResponsibilityKey`, line 104; `UnitKeyOf`, line 110).
  - The admin suite's `PlatformData` does the same with `at-`.
- **The scope** (`src/Libraries/Testing/UI.Automation.Runtime/src/TestScope.cs`):
  - `StepAsync` (lines 289–338) ends the previous step's tracing group (line 324), opens the next one, and shows its chapter card in recording mode.
  - `BecauseAsync` is at line 343, `AttachTextAsync` (an artifact through `Redact`) at line 400, `AddSecret` at line 414 and `Redact` at line 427.
  - `EndCoreAsync` (line 614), in order:
    1. keeps the screenshot;
    2. stops the trace (from line 654);
    3. writes the timeline, the review and the terminal recording (lines 677–710);
    4. builds the report and releases the browser;
    5. publishes the recording after the release (lines 742–746).

    `PublishRecordingAsync` (line 775) picks the set's files by their names and kinds (line 778).
- **The CLI suite's runs** (`src/Platform/Cli.AutomationTests/src/CliTest.cs`):
  - `Sform` (lines 85–99) runs `sform` through `SformRunner`, and `Verify` (lines 103–136) records a check.
  - The runner's options set `Finished = Record` (line 390) and `Verified` (line 391).
  - `Record` (lines 405–420) hands each finished run to the terminal recorder as a `TerminalRun`: the command line, the lines with their streams, the exit code, the duration, the input, the working directory and the variables' names. That happens only in recording mode, and not while `unrecorded` is set.
- **Recording sets.**
  - `RecordingSetFiles.All` (`src/Libraries/Testing/UI.Automation.Abstractions/src/RecordingSetFiles.cs:27`) is the order of writing: captions, chapters, SRT, timeline, cast, log, review, and the video last.
  - `ArtifactKind` has no kind for a model.
  - The Testiny publisher (`TestinyRecordingPublisher.cs:84`) and `RecordingStoreSets` (`RecordingStoreSets.cs:43-50`), through which repository mode publishes and reads back its sets, iterate `All`, and `RecordingSet` orders a set's files by it (`RecordingSet.cs:52-71`). So a new kind needs no change there.
  - The player knows the suffixes in `docs/42for.net/public/tools/recording-player/recording-set.js:17-36` and has the tabs Steps, Review and Log (`index.html:97-99`).
- **The timeline.** Only actions and `expect` calls of the trace are events (`src/Libraries/Testing/UI.Automation.Runtime/src/Recording/CallText.cs:7-10`); every other call is left out. A verification's event keeps its `Value` and `Expected`.
- **Playwright.** `ILocator.AriaSnapshotAsync` (Microsoft.Playwright 1.63) returns the accessibility tree of an element as YAML text: roles, names, texts and states, without styles.
- **The pull request routine.**
  - `src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1` (step 7, lines 386–440) reads `results.jsonl`, `recordings.jsonl` and `reviews.jsonl` and prints the table `| Test | Case | Outcome | Recording | Review |` (line 413) for the pull request's description.
  - `RecordingFreshness.CheckAsync` (`src/Platform/UI.Admin.AutomationTests/src/Narration/RecordingFreshness.cs:52`) reads a case's newest complete set through the case system's `ITestRecordingSource`.
  - The CLI's recordings are published by `.github/workflows/Platform.Cli.Recordings.yml`.
- **The admin suite** refuses JSON models (`src/Platform/UI.Admin.AutomationTests/src/Checks/ScenarioModelsTests.cs:28`) until its tools read them.
- **HTTP and MCP.** No test calls an API or an MCP server itself today. The journeys of Phase 6 will.

## Proposed Changes

### 1. The declared input: data in the model file

**1.1 Shared data.** A method's value is an array of variants, as today, or an object with two keys:

```json
{
  "Schema_Restore": {
    "$shared": { "configuration": { "a": 1 } },
    "$variants": [
      { "$name": "type", "$case": 491, "kind": "type" }
    ]
  }
}
```

- A variant's model is `$shared` with the variant's own model keys over it, key by key at the top level. A variant's key replaces the shared key whole, whatever its value is: an object, an array or a scalar.
- Nothing merges below the top level. A variant that changes one property of a shared object restates the whole object, so what a variant gets is what its file says.
- `$shared` holds model keys only. A descriptor in it is a problem, and so is any other `$` key at the method's level.
- An empty `$variants` is a problem, as an empty array is today.
- The parser collects these problems with the others (`ScenarioModelException`).
- `ScenarioVariant.Model` is the merged model, so `Bind` and the identity do not change.

**1.2 Data, not expectations (decision 11).** A model holds:
- the test's **parameters**: a kind, an address, a size;
- the **data the test creates**: annotations, schemas, configurations, key/value pairs, as values or as JSON documents (`JsonObject` or `JsonElement` properties of the record).

It does not hold expected results: texts the product prints, exit codes, counts, versions. Those stay in the code's checks. It holds no logic either: no conditions, loops or lists of steps. No check can tell a datum from an expectation, so this is a rule of review. The guide's chapter 10 states it with examples.

**1.3 Placeholders.** A string in a model may hold `<name>`, where the name is a letter followed by letters, digits and `-`, as the catalogue writes `<rst>`. Binding replaces nothing, because the values exist only at run time. The test fills them once per record (section 2): it names its keys first, then calls `var model = Fill(declared)`, which returns a new record with every string filled.

**1.4 The model's hash.** `ScenarioVariant.ModelHash` is `sha256:` of the merged model's canonical JSON: keys sorted, no whitespace. The input artifact records it (section 3), and the recording selector and the freshness check can use it later ([Later](#later)).

**1.5 The scope knows its variant.** The TUnit adapter already finds the variant for the identity (`FindVariant`). It hands the same variant to the scope through `TestScopeOptions.Variant` (`ScenarioVariant?`). A test without JSON models has none.

### 2. Placeholders in the scope

`TestScope.Placeholders`, a `PlaceholderMap`:

| Member | What it does |
|---|---|
| `string Set(string name, string value)` | Registers a value under `<name>` and returns the value. A name registered twice keeps the later value. A value shorter than 4 characters is not registered, as for secrets, so ordinary text is not replaced |
| `T Fill<T>(T record)` | Fills a whole record: serializes it with the models' options, fills every string, and binds the result strictly into a new record. The declared record stays as TUnit passed it. A test calls it once, after naming its keys |
| `string Fill(string text)` | Replaces each `<name>` with its value. An unknown name stays, and is logged once. A text in the test's code, such as an expected message, uses it |
| `JsonNode Fill(JsonNode document)` | The same over every string of a copy of the document; `Fill<T>` is built on it |
| `string Normalize(string text)` | The reverse: each registered value becomes `<name>`, the longest value first, matched ordinally. A value registered under two names takes the first |
| `IReadOnlyDictionary<string, string> Values` | For the input artifact |

**Placeholders the scope registers itself:**
- `<organization>`, `<project>` and `<view>` of the target;
- `<base-url>`, the target's address;
- `<run>`, the run's id, which every generated name of the run carries.

**The suites' generators** (`CliData`, `PlatformData`) register each value they make under `<kind-n>`: the kind (`rst`, `unt`, `kv`, `label`, …) and its order in the test, such as `<rst-1>` and `<rst-2>`. The order follows the test's code, so it is the same in every run of that code. A test that names a value (`Placeholders.Set("rst", key)`) replaces its automatic name.

Because the numbers follow the order of the calls:
- a change that adds a key earlier in a test renumbers the later ones once, in that change's own diff;
- a test that generates keys concurrently (`Task.WhenAll`) names them, since their order would differ between runs. The guide's chapter 10 says so.

`CreateDisposableProjectAsync` registers `<disposable-project>` in both suites.

### 3. The resolved input: `input.json`

Each attempt writes `input.json` to its artifacts at the end of the scope, through `Redact`. Schema `42.ui-automation.input.v1`:

```json
{
  "schema": "42.ui-automation.input.v1",
  "test": {
    "id": "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests/Schema_Restore/Schema_Restore(annotation)",
    "displayName": "Schema_Restore(annotation)",
    "cases": [{ "id": "489", "system": null }]
  },
  "attempt": 1,
  "model": {
    "resource": "_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests.json",
    "method": "Schema_Restore",
    "name": "annotation",
    "hash": "sha256:5d1c…",
    "value": { "kind": "annotation", "annotations": ["<rst>"], "address": ["<rst>"], "configured": "<rst>", "configuration": { "a": 1 } }
  },
  "placeholders": {
    "<run>": "20261220-101500-k3x9",
    "<rst>": "rst.cli-20261220-101500-k3x9-1f2e-dolor-amet",
    "<disposable-project>": "cli-20261220-101500-k3x9-p-7c1a-ipsum"
  },
  "run": {
    "runId": "20261220-101500-k3x9",
    "seed": 4711,
    "testSeed": 99231,
    "profile": "dev",
    "target": "http://localhost:7071/api",
    "organization": "cli-tests",
    "project": "main",
    "view": "default",
    "user": "u-4f2a9c1e"
  }
}
```

| Field | Meaning |
|---|---|
| `test` | The test's identity (`TestIdentity`): its id, display name and case links |
| `model` | The variant as declared, with `$shared` merged in, and its resource, method, name and hash. `null` for a test without JSON models |
| `placeholders` | Each placeholder and the value it took. Not secrets, but redacted anyway |
| `run` | The run's id, the session's seed and the test's (`SeededData.Seed`), the profile, the target without its query, the target's organization, project and view, and the user's `Fingerprint` (`u-` and 8 hex digits, never the e-mail address) |

### 4. The output model: `output.json`

Each attempt builds its output model while it runs (`TestScope.Output`, an `OutputModel`). The scope writes it at its end, also for an attempt that failed, which keeps what it reached. Schema `42.ui-automation.output.v1`:

```json
{
  "schema": "42.ui-automation.output.v1",
  "test": { "id": "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests/Schema_Restore/Schema_Restore(annotation)", "displayName": "Schema_Restore(annotation)", "cases": [{ "id": "489", "system": null }] },
  "attempt": 1,
  "outcome": "Passed",
  "steps": [
    {
      "index": 0, "caseStep": null, "title": "Preparation",
      "observations": {
        "sform story set <rst> -p <organization>.<disposable-project>": { "kind": "command", "exitCode": 0, "stdout": ["  1 │ {", "  2 │   \"Key\": \"<rst>\",", "…"] }
      }
    },
    {
      "index": 2, "caseStep": 2, "title": "Run sform story schema annotation restore --version 1 -f",
      "observations": {
        "sform story schema annotation restore <rst> --version 1 -f -p <organization>.<disposable-project>": {
          "kind": "command", "exitCode": 0, "stdout": ["Restored v1 of the schema for '<rst>' as v3."]
        }
      }
    }
  ]
}
```

- **Steps.** Index 0 is what the test does before its first step, which `chapters.vtt` also calls "Preparation". Each `StepAsync` opens the next step, with its `caseStep` (`null` for `Step("…")`) and its title.
- **Observations** are keyed by a name that is unique in the step. A name used again in one step gets ` #2`, ` #3`.
- **Names** pass through `Redact`, then `Normalize`, because a name may hold a secret or a generated key. A name longer than 120 characters is cut to 111 and ends with `…` and 8 hex digits of the full name's hash (`StableHash`), so two long names stay apart.
- **Values** are JSON. Each string passes through `Redact`, then `Normalize`, then the normalizers below.
  - A string of several lines becomes an array of its lines, so that a difference is a difference of lines.
  - A value keeps at most `Output:MaxLines` lines (default 200), with `"truncated": <the count left out>`. A string is cut at `Output:MaxValueLength` characters (default 2,000), with `…`.
- **Kinds:** `command` (section 5.1), `aria` and `url` (5.2), and `value` (section 6). The kinds `http` and `mcp` are kept for Phase 6 (5.3).
- **Normalizers.** Times in ISO 8601 become `<time>`, and GUIDs become `<guid>`. A suite adds its own patterns in `Output:Normalize`, as `{ "pattern": "…", "replacement": "<…>" }`. The CLI suite starts with none.

### 5. Filling it automatically

**5.1 Commands.** `OutputModel.ObserveCommand(TerminalRun run)` adds an observation named by the run's command line, by the rules of names in section 4, with:
- `exitCode`;
- `stdout` and `stderr`, or `screen` for a run in a pseudo terminal.

It keeps no times and no input: the input is the test's own, and the log keeps it.

The CLI suite calls it for every finished run. `Finished` becomes a method that observes the run and then hands it to `Record`, so outputs are kept in every profile, not only in recording mode. A run made while `unrecorded` is set (such as a sign-in) is not observed either.

**5.2 Pages.** At the end of each step, the scope observes its page, when `Output:AriaSnapshots` is on (the admin suite's `recording` profile, section 9) and the scope has a page:
- `page`: `Page.Locator(Output:AriaRoot).AriaSnapshotAsync()`, with a timeout of 2 s, as `aria` lines. The root is `main` by default, or `body` when no element matches it;
- `url`: the page's path, without its query and fragment, normalized.

A step ends when the next `StepAsync` starts (before its tracing group ends and before the next chapter card shows) or when the scope ends (before the trace stops). So each snapshot belongs to the step's own tracing group. A snapshot is no event of the timeline (`CallText` leaves it out). A snapshot that fails, because the page closed or navigated, records `{ "kind": "aria", "error": "…" }` and never fails the test. The pages of other contexts (`NewContextAsync`, `OpenBrowserAsync`) are not observed; a test observes them itself (section 6).

**The pilot measures first.** Before the recording profile turns snapshots on for every test, one area of the admin suite, Annotations, is recorded twice from one commit with `Output:AriaSnapshots` set for the run (`Record-Tests.ps1` with the area's selection and `-Preview`, so nothing is published).
- The diff of two runs of one commit should be empty, so every observation that differs is noise. The suite's `Output:Normalize` gets patterns for it, such as relative times and toasts.
- The review of the phase reports the time the snapshots added per test.

Only then does `testsettings.recording.json` turn them on.

**5.3 HTTP and MCP: in Phase 6.** No test calls the API or an MCP server itself today. An observer built now would have no user, and the guide could not show it. The journeys of Phase 6 are where tests first call them, so that phase builds both observers ([Later](#later)):
- an `HttpClient` from the scope, whose handler adds one observation per call: the method and the normalized path without the query (`GET /v1/configurations/<rst>`), the status, the content type, and the body. It never keeps the values of headers;
- the same for the calls of the MCP client.

**5.4 What is not observed.** The checks, which the timeline has with their values, and the test's actions, which return nothing of the product.

### 6. `Observe`

`AutomationTest` gets two methods, next to `Step` and `Because`:

```csharp
// Adds an observation of the product's answer to the output model of the attempt (TestScope.Output): a value as JSON,
// a string as its lines. Never throws: a value that cannot be serialized records its error.
protected void Observe(string name, object? value);

// The ARIA snapshot of the locator (kind aria), e.g. a grid or a dialog.
protected Task ObserveAsync(string name, ILocator locator);
```

- `value` is serialized with System.Text.Json (the web defaults, enums as names). A `JsonNode` is kept as it is, and a string as text.
- A name is trimmed, must not be empty, and follows the rules of names in section 4.
- Examples:
  - the admin suite: `await ObserveAsync("grid", annotations.Grid)` after a bulk create;
  - the CLI suite: `Observe("schema", get.JsonNode())`, the document a `get` printed, as data rather than lines.

### 7. Artifacts and recording sets

- `ArtifactKind` gets `Input` and `Output`, at its end.
- **The files** `input.json` and `output.json` are written through the `ArtifactCollector`. They are kept by `Output:Keep` (an `ArtifactPolicy`, `Always` by default) and listed in the report and `results.jsonl`, as the other artifacts are.
- **`RecordingSetFiles`** gets two kinds:
  - `Input`: `new("input.json", ".input.json", "input model")`;
  - `Output`: `new("output.json", ".output.json", "output model")`.

  `All` becomes `[Captions, Chapters, Srt, Timeline, Input, Output, TerminalCast, TerminalLog, Review, Video]`, so the video stays last.
- **Publishing.** `PublishRecordingAsync` (line 778) takes the two kinds as well. The Testiny publisher, `RecordingStoreSets` and `RecordingSet` go by `All`, so they need no other change.

### 8. The output diff

**8.1 `OutputModelDiff`** (`Runtime`, pure) compares two output models of one test and case, a base and a head:
- **Steps** are aligned by `caseStep`, else by their title. **Observations** are aligned by name.
- **Renamed commands pair up.** A changed argument renames a command's observation. So a `command` observation removed from a step and one added to it are paired when their subcommand words match: the leading words of the command line, before its first option or placeholder (`sform story schema annotation restore`). Each removed command pairs with at most one added command, in their order. A pair is one changed observation whose name changed too, and its output keeps its line diff.
- **The changes:** a step added or removed; an observation added, removed or changed.
- **A changed value** compares by JSON path (`$.stdout`, `$.exitCode`), and an array of lines by a line diff (the longest common subsequence).
- **The result**, `OutputDiff`, has `Same`, `Changes` (each with the step, the observation, the path, before, after and the kind) and the counts.

**8.2 `OutputDiffMarkdown`** renders the diffs for a pull request:
- one `<details>` per test, headed by the test, the case and the count of changes;
- per change, the step and the observation (`Step 2 · sform story schema annotation restore <rst> --version 1 -f`) and a `diff` block of its lines;
- at most 20 changes per test, then "and n more".

**8.3 The base** is the newest complete set of the case that has an `.output.json` and whose commit is an ancestor of the head's commit, not the head's own. Pull requests publish recordings too, so this keeps another open pull request's recording from being the base.
- **The sets** are read through the case system's `ITestRecordingSource`, as `RecordingFreshness.CheckAsync` reads one. A set's name carries its commit (`case-<id>-<yyyyMMdd>-<commit7>`, read by `RecordingSetName`).
- **The ancestry.** `GitCommitAncestry` (`Runtime`, behind `ICommitAncestry`) asks `git merge-base --is-ancestor <commit7> <head>` in the repository. Exit code 0 is an ancestor and 1 is not. Anything else, such as a shallow clone or a commit git does not know, is unknown.
- **The choice.** The base is the newest set known to be an ancestor, and sets known not to be are skipped. When no set is known to be an ancestor, the base is the newest set whose ancestry is unknown, and the report says "the base is not known to be on this branch's history".
- **CI.** Both recording workflows already check out the whole history (`fetch-depth: 0`): `Platform.UI.Admin.Recordings.yml`, and `Platform.Cli.AutomationTests.yml`, which `Platform.Cli.Recordings.yml` calls.

It is not the merge base's own recording: recordings of every commit of `main` are the service's work ([tholistic-languages.md](../tholistic-languages.md#pull-requests-before-and-after)). In a preview, the head is the attempt's own artifact.

**8.4 Where it runs:**
- **The admin suite.** An explicit test `OutputDiffUpdate` (in `Narration/`, like `RecordingSelectionUpdate`) reads the run's artifacts (`UITESTS_OUTPUT_DIFF_ARTIFACTS`), the head's commit (`UITESTS_OUTPUT_DIFF_HEAD`) and the selection, and writes `output-diff.json` and `output-diff.md` to the run's folder. `Record-Tests.ps1` runs it after its step 7, on the machine where git is, as it runs `RecordingSelectionUpdate`:
  - its table gets a column **Output**: `same`, `n changes`, `new` (no base) or `—` (no output model);
  - the report gets a section **Changes of the output** with the markdown.
- **The CLI suite.** The same explicit test, on the same code in `Runtime`. `Platform.Cli.Recordings.yml` adds its markdown to the job's summary.
- **It never fails (decision 12).** The diff changes no exit code. A base that cannot be read is a line in the report.

**8.5 The player** gets a tab **Model** with the set's input and output. `recording-set.js` reads `.input.json` and `.output.json` (its `Suffixes`), and `test/recording-player.test.mjs` tests it. The comparison view shows the output diff once the spike lands ([Later](#later)).

### 9. Settings

| Key | Default | Meaning |
|---|---|---|
| `Output:Enabled` | `true` | Each attempt writes `input.json` and `output.json` |
| `Output:Keep` | `Always` | When the two files are kept: `Always`, `OnFailure` or `Off`, as `Execution:Trace` |
| `Output:AriaSnapshots` | `false` | The page's ARIA snapshot at the end of each step; `true` in the admin suite's `testsettings.recording.json`, after the pilot's measurement (5.2) |
| `Output:AriaRoot` | `main` | The locator of the snapshot; `body` when it matches nothing |
| `Output:MaxLines` | `200` | The lines a value keeps |
| `Output:MaxValueLength` | `2000` | The characters a string keeps |
| `Output:Normalize` | `[]` | The suite's patterns, after `<time>` and `<guid>` |

`Output:Enabled` is on in every profile of both suites, and ARIA snapshots only in the admin suite's `recording` profile. Only published recordings are diffed, so the snapshots' time is spent where the diff is used. A run that is not recorded still keeps what sform printed and what tests observed, for reading a failure.

### 10. The pilot

**The CLI suite: `SchemaRestoreTests` takes its data from the model.** Its file becomes:

```json
{
  // SCH-TYP-06, SCH-ANN-06 and SCH-DSC-06 of docs/Platform/Cli.AutomationTests/test-cases.md: a Testiny case each.
  "Schema_Restore": {
    "$shared": {
      "schemas": {
        "v1": { "type": "object", "properties": { "req": { "type": "string" } }, "required": ["req"] },
        "v2": { "type": "object", "properties": { "req": { "type": "string" } } }
      },
      "configuration": { "a": 1 }
    },
    "$variants": [
      { "$name": "type", "$case": 491, "kind": "type", "annotations": ["<rst>", "<unt>"], "address": ["unt"], "configured": "<unt>" },
      { "$name": "annotation", "$case": 489, "kind": "annotation", "annotations": ["<rst>"], "address": ["<rst>"], "configured": "<rst>" },
      { "$name": "descendant", "$case": 490, "kind": "descendant", "annotations": ["<rst>", "<unt>"], "address": ["<rst>", "unt"], "configured": "<unt>" }
    ]
  }
}
```

- **The record** becomes `SchemaRestoreModel(SchemaKind Kind, string[] Annotations, string[] Address, string Configured, SchemaVersions Schemas, JsonObject Configuration)`.
- **The test:**
  1. names its keys: `Placeholders.Set("rst", CliData.ResponsibilityKey())`, and `Placeholders.Set("unt", CliData.UnitKeyOf(rst))` for type and descendant;
  2. fills the model once: `var model = Fill(declared)`;
  3. writes the two schemas from the model;
  4. sets the configuration with `-x` from its keys.
- **`SchemaTarget` keeps** only what the model must not hold: the noun of `sform story schema <noun>`, from the kind, and the subject, because sform's name for the schema is part of the expected messages.
- **The checks do not change.**

**Every test of both suites** gets the automatic output model: the CLI suite's runs (5.1) in every profile, and the admin suite's ARIA snapshots (5.2) in its recording profile, once the measurement on Annotations is done. The admin suite keeps its guard against JSON models: its input artifacts have `model: null`. One test of the admin suite's Annotations area observes its grid explicitly, as the guide's example of `ObserveAsync`.

### 11. Docs

- **The reference** (`docs/Libraries/Testing/UI.Automation/readme.md`):
  - "Variants from JSON models": `$shared`, `$variants`, the rule of section 1.2 and placeholders;
  - a new section "Input and output models": the files, their schemas, `Placeholders`, `Observe`, the settings and the diff with its base.
- **The guide**, with the implementation, because its examples are excerpts of the code: `GuideExcerpts` allows sketches only of the phases to come (`PhasesToCome`, 4 to 6), and this work joins them only once the roadmap numbers it:
  - chapter 10: shared data, placeholders, `Fill` once per record, and naming the keys a test generates concurrently;
  - chapter 09: the two files in a recording set and the player's tab;
  - chapter 14: reading the output diff of a pull request.
- **[tholistic.md](../tholistic.md):** the principle "Evidence over trust" names the two models.
- **[tholistic-plan.md](../tholistic-plan.md):** the roadmap's row (section 13).
- **The suites' pages:** the Output column of `Record-Tests.ps1` (`docs/Platform/UI.Admin.AutomationTests/automation-tests.md`), and the job summary of the CLI's recordings (`docs/Platform/Cli.AutomationTests/automation-tests.md`).
- **`CLAUDE.md`:** the Runtime library's line (placeholders, the input and output models), and the pull request routine's table.
- **`docs/github/workflows.md`:** `Platform.Cli.Recordings.yml`.

### 12. Tests

- **`UI.Automation.Runtime/test`:**
  - the parser: `$shared` and `$variants`, the shallow merge (a variant's object replaces the shared one whole), and the problems of 1.1;
  - `ModelHash`;
  - `PlaceholderMap`: `Fill<T>` of a record (a new instance, every string filled, the declared one unchanged), fill, normalize with the longest value first, short values ignored, a name registered again;
  - `OutputModel`: steps, names repeated in a step, names redacted and cut with their hash, the normalizers and the limits, a value that cannot be serialized, `ObserveCommand`;
  - the ARIA snapshot at the end of a step, and its failure, on the mocked page of `TestScopeRecordingTests`;
  - the writing of `input.json` and `output.json`, also after a failed attempt;
  - `OutputModelDiff`: aligned steps, a line diff, added and removed observations, renamed commands paired by their subcommand words, the same output;
  - the base's choice with a fake `ICommitAncestry`: an ancestor chosen over a newer set of another branch, and the fallback when ancestry is unknown; `GitCommitAncestry`'s reading of git's exit codes;
  - `OutputDiffMarkdown`.
- **`UI.Automation.Abstractions/test`:** the order of `RecordingSetFiles.All`, with the video last.
- **The CLI suite's self tests:** a run is observed in every profile, and not while `unrecorded` is set. The pilot's model binds, and its placeholders fill.
- **The admin suite's checks:** `OutputDiffUpdate` against recordings in memory, like `RecordingFreshnessTests`.
- **The player:** the suffixes and the Model tab's reading, in `docs/42for.net/test/`.

### 13. Where it goes in the roadmap

A phase of its own, after Phase 4 and before Phase 5:
- the plan of a run (Phase 4) can list each test's `ModelHash`;
- the step classes of Phase 5 are then observed as they run.

The phases keep their numbers. The roadmap names the new phase "Input and output models". It has no Linear issue of its own: 424-433 tracks it with Phases 4 to 6.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-20 | The input model (decision 11) | Parameters and data, with placeholders. The expected results stay in the code's checks, and the model holds no logic. The run keeps the resolved input as an artifact |
| 2026-12-20 | The output model (decision 12) | An artifact per attempt, apart from the input, filled automatically and by `Observe`. Its difference shows on a pull request, and it never fails a test |
| 2026-12-20 | Its issue | 424-433, with Phases 4 to 6, and no issue of its own |

Decided on the review of this spec (2026-12-20), each as the spec recommended:

| Choice | Answer | Why | The alternatives not taken |
|---|---|---|---|
| Shared data | `$shared` and `$variants` per method; a variant's top-level key replaces the shared one whole (a shallow merge) | One rule with no surprise in nested objects; a variant that overrides a value restates it | A deep merge; a `$shared` of the whole file; no sharing |
| Filling placeholders | Once per record: the test names its keys, then calls `var model = Fill(declared)` | No value is missed, and the record stays immutable. TUnit binds models at discovery, before any key exists | `Fill` per value; a wrapper that fills itself through the current scope |
| Generated keys | Automatic placeholders by kind and order (`<rst-1>`); a name the test gives wins, and keys generated concurrently are named | Quiet diffs without work in each test | Only the names tests give; the kind without a number |
| Pages | An ARIA snapshot of `main` at the end of each step; the pilot measures its time and noise on Annotations first | What the user sees, as text, with no work in the tests | Only at the test's end, plus `ObserveAsync`; only `ObserveAsync` |
| Profiles | Input and output in every profile; ARIA snapshots only in the admin suite's `recording` profile | Only recordings are diffed, so the snapshots' time is spent where the diff is used | Everything in every profile; only in recording mode |
| Command names | The normalized command line, redacted, cut at 120 characters with a hash; the diff pairs renamed commands by their subcommand words | The name says what ran, and a changed argument keeps its output's line diff | Its position in the step (`run 3`), which moves |
| The base of the diff | The newest set whose commit is an ancestor of the head, with a marked fallback | Another open pull request's recording is never the base | The newest older set; the merge base's recordings (the service, [Later](#later)) |
| Schema names | `42.ui-automation.input.v1` and `42.ui-automation.output.v1`. The contract's spec names all four artifacts later, and readers then accept both names | All four artifacts stay named alike (with `42.ui-automation.timeline.v1` and `42.ui-automation.review.v1`), and no file is rewritten | `tholistic.*` for the two new files now; all four renamed now |
| HTTP and MCP | Both observers in Phase 6 | No test calls the API or an MCP server today, so an observer now would have no user | The HTTP observer in this phase |

## Later

- **The player's comparison view** (`spike/recording-player/compare`): the output diff beside the video's changes, aligned by step.
- **The QA review** gets each step's observations as evidence, beside the timeline.
- **The admin suite's JSON models** (the Later of Phase 1). Then the recording selector and the freshness check also hash the model (`ModelHash`).
- **HTTP and MCP calls** in the journeys of Phase 6, through observers of their clients (5.3).
- **The contract's names** of the four artifacts (`timeline`, `review`, `input`, `output`), decided once in its spec, with readers that accept both names.
- **The plan of a run** (Phase 4) lists each test's `ModelHash`.
- **The service:** the diff against the merge base, and the comment on a pull request by a bot.
- **Other languages:** the artifact kinds `input` and `output` of [the contract](../tholistic-contract.md).
