# Input and Output Models, Corrections

> **Status:** plan, before implementation. It is an addendum to [Input and Output Models of a Test](2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md), which was decided on 2026-12-20 and is called "the decided spec" here. The decided spec stays the source of truth where this one is silent. Where the two differ, this one counts. It is part 3 of [tHolistic: Phases 4 to 6](2026-12-21%20tHolistic%20Phases%204%20to%206.md). Linear: [424-433](https://linear.app/424fun/issue/424-433). The choices this spec makes are in [Decisions](#decisions).

## Problem

The decided spec says what the two models are. Before the code, its statements were checked against the libraries and both suites, and the parts that depend on Playwright, `System.Text.Json` and the player were tried in probes. Three kinds of problems came out.

1. **Mismatches.** Some statements do not fit the code. `ArtifactKind.Output` already exists. The runtime does not know an organization, a project or a view. A test's clean-up runs before the scope ends, so the last snapshot would show the page after the clean-up.
2. **Holes.** Some cases have no rule. Two rules for a value with two names contradict each other. A poll repeats a command an unknown number of times. The base of the diff is asked from git in a way that finds no recording of a merged pull request. Two previews of one commit have no base at all, because previews publish nothing.
3. **Noise.** Two runs of one commit would differ in many places: the words of generated names, sform's dates, folders, the name of the leased user. A diff that is never empty is not read.

This spec settles each of them once, with the types, the order of the work and the tests, so that two people can build it at the same time.

## Current State

Read at commit `3a742140f`. Paths without a root are below `src/Libraries/Testing/`.

- **The scope** (`UI.Automation.Runtime/src/TestScope.cs`):
  - `StepAsync` (line 289) checks its arguments, reads the case step's expected result, adds the step (line 312), then ends the group of the step before and opens the next one (lines 315–329).
  - `EndCoreAsync` (line 614) ends the last group, stops the trace and writes the recording. Then it closes the contexts, keeps the video (line 715), writes `console.log` (line 720), makes the report (line 739) and publishes the recording (`PublishRecordingAsync`, line 775). A file added after the report is in no report.
  - `PublishRecordingAsync` picks the files at line 778.
- **The hooks** (`UI.Automation.Runtime.TUnit/src/AutomationTest.cs`): `EndUiTest` (line 76) runs the test's clean-up (line 92) before `EndAsync` (line 121). `BeginUiTest` (line 54) makes the scope's options in `CreateScopeOptions` (line 154).
- **Artifact kinds** (`UI.Automation.Abstractions/src/ArtifactKind.cs:10`): `Output` is the kind of an attached text. It is the default of `AttachTextAsync` (`TestScope.cs:400`), and the CLI suite's `sform-<n>.txt` files have it.
- **The setup contract** (`UI.Automation.Runtime/src/IUiAutomationSetup.cs`) has default interface members. `AutomationSessionOptions.FromSetup` copies them. The names of the target are in `src/Platform/Automation.Shared/src/PlatformTargetSettings.cs:17-21`, which the libraries do not reference.
- **Settings.** A list merges over the layers by index. `Users:Pool` has its own rule: the highest layer that gives it gives all of it (`ResolvePool`, `UI.Automation.Runtime/src/Settings/UiAutomationSettingsLoader.cs:282`).
- **Redaction.** `AutomationSession.Redact` hides the settings' secrets and every pool user's e-mail as `***`. `TestScope.Redact` (line 427) adds the secrets of `AddSecret`.
- **The seed.** `Execution:Seed` is null in both suites (`testsettings.json`, line 38 of the admin suite and line 63 of the CLI suite), so each run has another one. The run's id is random and does not come from the seed (`AutomationSession.NewRunId`, line 340).
- **The CLI suite** (`src/Platform/Cli.AutomationTests/src/`):
  - `Sform` (`CliTest.cs:91`) runs a command, and runs it again after an expired session (`CliTest.SignIn.cs:92`).
  - `EventuallyAsync` (`CliTest.cs:192`) repeats a read every 5 s.
  - The runner calls `Finished = Record` (line 390) for each finished run, after it registered the secrets it found (`Running/SformRunner.cs:217-239`).
  - `TerminalRun` (`UI.Automation.Runtime/src/Recording/Terminal/TerminalRun.cs`) has the lines of both streams in the order they arrived. It does not say whether the run had a terminal.
- **The admin suite** (`src/Platform/UI.Admin.AutomationTests/src/`) builds its `PlatformData` at one place (`PlatformTest.cs:27`). The admin UI has no `main` landmark, and its dialogs, menus and toasts are children of `body`.
- **The history.** Pull requests are merged by rebase, so their commits have new ids on `main`. Recordings are published from the branches of pull requests. So `git merge-base --is-ancestor` answers 1 ("no ancestor") for the commit of a published set also after the merge. For example, `3a6b6db`, whose recordings are published, is on `main` as `dbcc0f28b`. `git cherry` compares the changes and not the ids, and it finds such a commit.
- **The recording script** (`src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1`) records each test in one layout, desktop or phone (lines 263–266). In the container the artifacts are in `/out/artifacts`, so the paths in `results.jsonl` do not exist on the host. Every `UITESTS_*` variable is a setting, so its own variables are `RECORDING_*` (lines 111–115).
- **Checked with probes on 2026-12-21** (Microsoft.Playwright 1.63, Chromium; .NET 10):
  - An ARIA snapshot of a page with 200 grid rows has 1,007 lines and takes 30 to 36 ms, 71 ms the first time. A grid row has five lines.
  - A snapshot of a locator without a match waits its whole timeout. A locator with several matches throws.
  - The value of `<input type="password">` is in the snapshot as plain text, with its whitespace collapsed and trimmed. When the line needs quotes, `\` and `"` in the value are escaped, and nothing else is.
  - Under an open dialog that hides the page, the snapshot of `main` is empty, and that of `body` has the dialog.
  - The default JSON encoder writes `<rst>` as `\u003Crst\u003E`. A call `Fill(jsonObject)` binds to the generic `Fill<T>` and not to an overload with `JsonNode`.
  - `sform --version` prints `1.0.3.14964 (1.0.3+3a742140f0)`, which is another text in every commit.
  - The player's Model tab works as a prototype with its tests. They need no `node_modules`.

## Proposed Changes

### 1. The corrections in one table

| # | The decided spec says | The code or the probe shows | What is built |
|---|---|---|---|
| 1 | `ArtifactKind` gets `Input` and `Output` (7) | `Output` exists, for attached texts | `InputModel` and `OutputModel` at the end of the enum ([9](#9-the-files-the-artifacts-and-the-sets)) |
| 2 | The scope registers `<organization>`, `<project>`, `<view>` (2) | The runtime does not know them | The setup gives them ([3](#3-the-names-of-the-target)) |
| 3 | A value with two names takes the first, and a test's name replaces the automatic one (2) | The automatic name always comes first, so the two rules contradict each other | A name from `Set` removes the automatic name. Between two names from `Set` the first counts ([4](#4-placeholdermap)) |
| 4 | A value shorter than 4 characters is not registered (2) | `Fill` would leave `<n>` in the data | It fills, and it is never normalized ([4](#4-placeholdermap)) |
| 5 | A name registered twice keeps the later value (2) | The earlier value is already in outputs | The later value fills. The earlier one still normalizes ([4](#4-placeholdermap)) |
| 6 | Each value is replaced, matched ordinally (2) | `default`, `automation` and `billing` are ordinary words | The target's names are replaced as whole tokens only. The value `default` is never replaced ([4](#4-placeholdermap)) |
| 7 | `JsonNode Fill(JsonNode)` (2) | The generic overload wins | `FillJson(JsonNode)` ([4](#4-placeholdermap)) |
| 8 | `Fill` fills every string (2) | A dictionary's key is a property name, not a string value | Property names are filled too ([4](#4-placeholdermap)) |
| 9 | A string passes through `Redact`, then `Normalize`, when it is observed (4) | A secret or a name may be registered after the value was printed | Observations stay raw, and everything is applied once at the end ([6](#6-the-output-model)) |
| 10 | A name passes through `Redact` and `Normalize` (4) | A GUID or a time in an argument would rename the command in every run | Names pass through the patterns as well ([6](#6-the-output-model)) |
| 11 | A string of several lines becomes an array (4) | `stdout` would be a string for one line and an array for two | `stdout`, `stderr`, `screen` and `aria` are always arrays ([6](#6-the-output-model)) |
| 12 | `Observe` never throws, and its name must not be empty (6) | Both cannot hold | An empty name throws. A value never does ([6](#6-the-output-model)) |
| 13 | A snapshot at the end of the last step (5.2) | The clean-up runs before the scope ends | `CompleteStepsAsync` runs before the clean-up ([7](#7-the-end-of-a-step)) |
| 14 | The root is `main`, or `body` when nothing matches (5.2) | A missing match costs 2 s. The admin UI has no `main` | The count is asked first. The admin suite sets `body` ([7](#7-the-end-of-a-step), [10](#10-settings)) |
| 15 | Nothing about password fields | Their values are in the snapshot | They are masked, in the two forms a snapshot writes ([7](#7-the-end-of-a-step)) |
| 16 | `ObserveCommand(TerminalRun)` (5.1) | It has no terminal flag, and it mixes the streams | `ObserveCommand(CommandOutput)` ([8](#8-the-commands-of-the-cli-suite)) |
| 17 | Every finished run is observed (5.1) | Polls, renewed sessions and clean-up runs give a varying number | Only the last read of a poll and the accepted run are observed. Runs of the clean-up are not ([8](#8-the-commands-of-the-cli-suite)) |
| 18 | The CLI suite starts without patterns (4) | sform prints `yyyy-MM-dd HH:mm`, which is not ISO 8601 with a `T`, the id of the leased user's account, and a version that is new in every commit | It starts with four patterns ([10](#10-settings)) |
| 19 | Generated values differ in every run (Current State) | Their words come from a random seed. Only the run's id must differ | The recording profiles fix the seed ([5](#5-what-the-suites-register)) |
| 20 | `Output:Keep` decides which files are kept (9) | With `OnFailure` no published set would have models | A recorded attempt always keeps both ([9](#9-the-files-the-artifacts-and-the-sets)) |
| 21 | `UITESTS_OUTPUT_DIFF_*` (8.4) | Each `UITESTS_*` variable becomes a setting | `OUTPUT_DIFF_*`, like `RECORDING_*` ([11](#11-the-diff)) |
| 22 | The base is a published set of an ancestor (8.3) | Two previews of one commit have none | A folder of artifacts can be the base ([11](#11-the-diff)) |
| 23 | At most 20 changes per test (8.2) | GitHub takes 65,536 characters in a description, and hides `<rst>` outside code | The whole text is bounded, and names are in code ([11](#11-the-diff)) |
| 24 | Steps are aligned by `caseStep`, else by title (8.1) | A number may come twice, for example in a loop | The occurrence belongs to the key ([11](#11-the-diff)) |
| 25 | `ObserveAsync("grid", annotations.Grid)` (6) | The locator is `AnnotationGrid` (`Pages/AnnotationsPage.ANN.cs:17`) | [15](#15-the-pilot-and-the-example) |
| 26 | "The admin suite keeps its guard against JSON models" (10) | Part 2 of the work removes the guard | The sentence no longer holds. The admin suite may take JSON models, and its `input.json` then has the model |
| 27 | The base is the newest set whose commit is an ancestor of the head, by `git merge-base --is-ancestor` (8.3) | A merge by rebase gives the commits new ids, so the recordings of merged pull requests would never be a base. And the second recording of a pull request would be compared with its first, so the changes of the first would no longer be in the description | `git cherry` is asked too, and the history is that of the point where the branch starts ([11](#11-the-diff)) |

### 2. The declared input

The rules of `$shared`, `$variants` and `ModelHash` are here. `ModelHash` is built in part 2 of the work, [Shared Code and JSON Models in the Recording Tools](2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md), because those tools need it first. `$shared` and `$variants` are built in this part. `ScenarioVariant.Model` then is the merged model, so the hash and the tools of part 2 follow without a change.

**2.1 The parser** (`Scenarios/ScenarioModelParser.cs`). `ReadMethod` (line 131) takes an array, as today, or an object. All problems start with `{source}: {method}: `:

| Case | Problem |
|---|---|
| The value is neither an array nor an object | `the value must be an array of variants, or an object with $shared and $variants, not {Show(value)}.` |
| `$variants` is missing | `$variants is missing.` |
| `$variants` is no array | `$variants must be an array of variants, not {Show(value)}.` |
| `$variants` is empty | The text of today's empty array |
| `$shared` is no object | `$shared must be an object, not {Show(value)}.` |
| A `$` key in `$shared` | `$shared: {key} is a descriptor; $shared holds model keys only.` |
| Another key beside the two | `{key} is not a key of a method; the keys are $shared and $variants.` |
| A variant's key that equals a shared key only when the case is ignored | `{variant}: {key} and the shared key {shared} differ only in case.` |

- Repeated keys in `$shared` are reported once, with the path `$shared.…`.
- The merged model has the shared keys first, in their order. An override takes the place of the shared key. The variant's own keys follow.
- A variant's location stays `Method[index]`, with its index in `$variants`.
- A shared value that does not bind is reported once per variant. That is accepted, because `Bind` knows the merged model only.

**2.2 The hash** (`Scenarios/ScenarioVariant.cs`, from part 2):

```csharp
// "sha256:" and the lower-case hex digits of the merged model's canonical JSON: the keys of every object sorted by
// ordinal, arrays in their order, no whitespace. A number keeps its text, so 1.0 and 1 have different hashes.
public string ModelHash => CanonicalJson.HashOf(Model);
```

**2.3 The scope's variant.** `TestScopeOptions` gets `public ScenarioVariant? Variant { get; set; }`. `CreateScopeOptions` gets a parameter for it, and `BeginUiTest` passes `TestIdentityFactory.FindVariant(…)`, which reads from a cache.

**2.4 The plan of a run.** The plan of Phase 4 ([The Plan of a Run](2026-12-21%20The%20Plan%20of%20a%20Run.md)) reserves the field `model` of each test and writes `null`. It is now the `ModelHash` of the test's variant, `"model": "sha256:…"`, and stays `null` without a JSON model. So two plans show which tests got other data.

### 3. The names of the target

`IUiAutomationSetup` gets a default member, and `AutomationSessionOptions.FromSetup` copies it:

```csharp
// The names of the fixed things of the target that a test's models may name, such as organization, project and view:
// each is a placeholder <name> of every test, and a fact of the run in input.json. None by default.
IReadOnlyDictionary<string, string> TargetPlaceholders(UiAutomationSettings settings) => new Dictionary<string, string>();

// AutomationSessionOptions
public Func<UiAutomationSettings, IReadOnlyDictionary<string, string>>? TargetPlaceholders { get; set; }
```

- `AutomationSession.StartAsync` calls it once, before the target check. A name that is no placeholder name, that is one of the fixed fields of `run` ([9](#9-the-files-the-artifacts-and-the-sets)), or that the scope registers itself (`run`, `base-url`, `user`) fails the start with a `UiAutomationSettingsException`. An empty value is left out.
- `PlatformTargetSettings` gets `public IReadOnlyDictionary<string, string> Placeholders()`, which returns `organization`, `project` and `view`. `PlatformAutomationSetup` and `CliAutomationSetup` return it from their target.
- The projects of `Target:RoleProjects` are not registered. They are constants of the target, so they cause no noise. `run.project` is the project of the target, also for a test that works in a role project.

### 4. `PlaceholderMap`

New, `UI.Automation.Runtime/src/Models/PlaceholderMap.cs`. It is thread-safe with its own lock.

```csharp
namespace _42.Testing.UI.Automation.Runtime.Models;

// location: where the test's model is, such as "SchemaRestoreTests.json: Schema_Restore[0] (type)", for Fill's messages.
public sealed partial class PlaceholderMap(Action<string>? warn = null, string? location = null)
{
    // Names a value; returns it. forms: other texts of the same value, such as a path with the other separator.
    public string Set(string name, string value, params string[] forms);

    // Gives a generated value the automatic name <kind-n>, n counting from 1 per kind; returns the value. A value that
    // has a name already keeps it, and no number is used.
    public string Next(string kind, string value);

    // A name of the target: replaced as a whole token only.
    internal void SetTarget(string name, string value);

    public T Fill<T>(T record)
        where T : notnull;

    public string Fill(string text);

    public JsonNode FillJson(JsonNode document);

    public string Normalize(string text);

    // "<rst>" and its value, in the order of registration.
    public IReadOnlyDictionary<string, string> Values { get; }
}
```

**Names.** A name is a letter, then letters, digits and `-` (`^[A-Za-z][A-Za-z0-9-]*\z`). `Set("<rst>", …)` throws an `ArgumentException` that says `without the angle brackets`. An empty value is refused too.

**One value, several names.**
- `Set` on a value that has an automatic name removes the automatic name. Its number is not used again, so the later numbers do not move.
- Between two names from `Set`, the first normalizes. Both fill.
- `Set` with a name that exists: the later value fills and is in `Values`. The earlier values still normalize to the name.

**Filling.**
- `Fill<T>` serializes the record by its own type with the options of `ScenarioVariant.Bind`, which become internal and shared. It fills every string and every property name, then binds the result strictly. The result is always a new instance.
- Two property names that become equal are an error with their path. `Fill<T>` throws a `ScenarioModelException` whose message starts with `location`, or with the type's name when there is none. The scope passes the location of its variant.
- `Fill<T>` given a `JsonNode`, a `JsonDocument` or a `JsonElement` throws an `ArgumentException` that says `use FillJson`.
- An unknown name stays as it is and is logged once per scope.

**Normalizing.**
- All values are one regular expression, the longest first, and one pass over the text. A chain of replacements would also change the placeholders it wrote before. The expression is built again after the next registration.
- The match is ordinal. A name from `SetTarget` matches only when no letter, digit, `_` or `-` is next to it, so `sform-automation` keeps its text when the project is called `automation`.
- A value under 4 characters fills and is in `Values`, but it never normalizes. The same holds for the target's name `default`, because "default" is in many texts of the product.

**What the scope registers itself**, in its constructor: `<run>`, with the run's id, the id with `_` for `-`, and that in upper case, because keys of the key/value store and names of variables have these forms; `<base-url>`, the target's address without user info, query and trailing `/`; and the names of [3](#3-the-names-of-the-target). After the lease it registers `<user>`, the leased user's `DisplayName`, when the pool gives one. The mock pool of the admin suite gives none, and needs none: the mock UI shows the same person to every test. The further users of `LeaseAnotherUserAsync` get `Next("user", …)`.

An e-mail address of the pool needs no placeholder. `Redact` runs first and shows each of them as `***`, whichever user was leased.

`TestScope` gets `public PlaceholderMap Placeholders { get; }`. `AutomationTest` gets three protected members: `Placeholders`, `T Fill<T>(T record)` and `string Fill(string text)`. They work also with `Output:Enabled` off, because tests depend on them.

### 5. What the suites register

**5.1 The generators.** `CliData` and `PlatformData` get a last constructor parameter `PlaceholderMap? placeholders = null`, and the base classes pass the scope's. A generator registers what it returns, and only the outermost of nested generators does so for the same value. Registering draws nothing from the seed.

| Generator | Kind | Suite |
|---|---|---|
| `OrganizationKey` | `org` | Admin |
| `ProjectName` (CLI), `ProjectKey` (admin) | `prj` | Both |
| `ViewName` | `view` | Both |
| `MachineName` | `mach` | Both |
| `AnnotationKey` | Its type code: `rst`, `sbt`, `unt`, … | Both |
| `AnnotationPart`, also when `AnnotationKey` calls it | `part` | Both |
| `KeyValueKey` | `kv` | Both |
| `LabelName` | `label` | Both |
| `Value`, `EnvironmentPrefix` | `value`, `prefix` | CLI |
| `RecipientId`, `Email` | `recipient`, `email` | Admin |

- A key and its generated part both get a name, because the product also prints the bare part, for example in a tree. The longest value is replaced first, so a whole key shows as `<rst-1>`.
- `SecretValue` is never registered. It is a secret and goes to `AddSecret`.
- Titles, descriptions, texts and documents are not registered. The fixed seed repeats them, and the run's id in them becomes `<run>`.
- `CreateDisposableProjectAsync` calls `Placeholders.Set("disposable-project", …)` in both suites with the bare name of the project, without the organization. No test creates two such projects today.
- The device code of a sign-in is `Placeholders.Set("user-code", prompt.UserCode)`: in `DeviceCodeSignIn.SignInAsync`, right after the prompt is read (line 68), and in the test of case 239, which reads its second prompt itself (`DeviceCodeSignInTests.cs:181`). sform prints the code in three forms, and a pattern would need all of them.

**5.2 The folders of the CLI suite.** `CliTest` registers each folder where it makes it, with the form that has `/` for `\`: `<work>` in the getter of `WorkingDirectory` (line 76), and `<home>` in `CreateHome` (line 447). `FreshHome` and `NewMachineHome` use `Next("home", …)`.

**5.3 The seed.** Both `testsettings.recording.json` files set `"Execution": { "Seed": 4711 }`, so the words of generated names and texts repeat in every recording. The widths of the columns in sform's tables depend on these names, so a placeholder alone would not make two outputs equal. It was checked which generators need randomness to be unique:
- Every name that must be unique on a target has the run's id, which stays random. Within a run, the test's id is part of the seed.
- `Value`, `EnvironmentPrefix`, `TenantId` and short texts need not be unique.
- `SecretValue` and the admin suite's RSA keys do not come from the seed and stay random.

A second attempt of a test has another seed, as today. So a recording of a passed second attempt may differ in its words. That is accepted.

### 6. The output model

New, `UI.Automation.Runtime/src/Models/OutputModel.cs`, with its own lock:

```csharp
public sealed class OutputModel
{
    // An observation of the kind value. Throws for an empty name, and for an ILocator or a Task as the value (use
    // ObserveAsync; await it). Any other value is never an exception: what cannot be serialized records its error.
    public void Observe(string name, object? value);

    // The ARIA snapshot of the locator (kind aria), also without Output:AriaSnapshots.
    public Task ObserveAsync(string name, ILocator locator);

    public void ObserveCommand(CommandOutput command);

    internal void Step(RecordedStep step);
    internal void Close();
    internal IReadOnlyList<OutputStep> Build(Func<string?, string> redact, PlaceholderMap placeholders);
}

// A finished run of a command: its streams as plain text, or its screen when it ran in a terminal.
public sealed record CommandOutput(string CommandLine, int ExitCode, string StdOut, string StdErr, string? Screen = null);

public sealed record OutputStep(int Index, int? CaseStep, string Title, JsonObject Observations);
```

`TestScope` gets `public OutputModel Output { get; }`. `AutomationTest` gets the protected `Observe` and `ObserveAsync` of the decided spec, which call it.

**When it does nothing.** With `Output:Enabled` off, and in a scope with `Record = false` (the target check), every call returns at once. After `Close`, observations and steps are ignored, because a test body that timed out may still run. The first `Observe` or `ObserveAsync` after it logs a warning. `ObserveCommand` logs none, because the clean-up of many tests runs commands.

**At the call.** The observation goes to the step that is current. `Observe` serializes at once, because the object may change later: the web defaults, enums as names, the relaxed encoder. A `JsonNode` is cloned. `null` gives `"value": null`. An exception becomes `"error": "<type>: <message>"`, one line of at most 200 characters.

**At the end.** `Build` runs once, on a copy, in this order: `Redact`, the placeholders, `<time>` and `<guid>`, the suite's patterns, the split into lines, the cuts. So a secret or a name that was registered late applies to everything, and a placeholder never keeps a secret visible. When a secret is a part of a registered value, the value no longer matches after `Redact` and gets no placeholder. No name of the two suites contains a secret.

| Rule | Detail |
|---|---|
| Names | Trimmed, redacted, normalized with all patterns, one line. Over 120 characters: the first 111, `…` and 8 hex digits of `StableHash.Fnv1a32` of the normalized name. Then ` #2`, ` #3` for a name used again in the step |
| Property names of a JSON value | Redacted and normalized like strings. Two equal ones get ` #2` |
| Lines | Split at `\r\n`, `\n` and `\r`, without one empty line at the end. `stdout`, `stderr`, `screen` and `aria` are always arrays. An empty stream is left out |
| `<time>` | `\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z\|[+-]\d{2}:?\d{2})?` |
| `<guid>` | Only the form with hyphens, not next to a letter or a digit. 32 hex digits alone may be a hash of content |
| Limits | `MaxLines` for each array, `MaxValueLength` for each line and string. One `truncated` per observation, the sum of the lines left out |
| Patterns | A timeout of 1 s each. A timeout becomes the observation's `error` |
| Steps | Step 0, `Preparation`, only when it has observations. Every later step, also an empty one |

A list that is cut shows an inserted line as one line added and one removed at the end. That is accepted.

**Kinds.** `{ "kind": "command", "exitCode", "stdout", "stderr" }` or with `screen`; `{ "kind": "aria", "aria": […] }`; `{ "kind": "url", "url": "/…" }`; `{ "kind": "value", "value": … }`. Any of them has `error` in place of its data when it failed. `http` and `mcp` are reserved for Phase 6, which adds them through one more internal method of `OutputModel` with the same rules.

### 7. The end of a step

`TestScope` gets one public method:

```csharp
// Ends the last step for the output model: the snapshot of the page as the test left it. After it, nothing is observed
// any more. The engine adapter calls it before the test's clean-up, and EndAsync calls it for a scope without one. Once:
// later calls return the same task. Never throws.
public Task CompleteStepsAsync();
```

**The order in `StepAsync`:** the checks of the arguments, the snapshot of the step that ends, the expected result of the case, `steps.Add` with `Output.Step`, then everything as today. So the snapshot is in the trace's group of its own step, and the preparation gets one too. **The order at the end:** `EndUiTest` calls `CompleteStepsAsync` before `CleanUpCoreAsync`, also when the scope did not start. `EndCoreAsync` calls it before anything else.

Runs that the clean-up starts, and processes it kills, are therefore not observed. They do not answer the case. The recording's terminal shows them as today.

**The snapshot** (new, `Models/AriaSnapshots.cs`, internal), with `Output:AriaSnapshots` on and an open page:

1. `Page.Locator(Output:AriaRoot)`, or `body` when `CountAsync()` is 0. Then `.First`, because several matches throw.
2. The values of `input[type=password]` below the root, with one `EvaluateAllAsync`.
3. `AriaSnapshotAsync()`. Each of the values is replaced by `***` in two forms: with its whitespace collapsed to single spaces and trimmed, and the same with `\` and `"` escaped. A value under 4 characters is replaced only as the whole text of a text box line. The JSON encoders of .NET are no help here, because they also escape characters that Playwright leaves as they are.
4. The observation `page` with the lines, and the observation `url`: the path of `Page.Url`, percent-decoded, without query and fragment.

- **The limit.** The three calls to Playwright (the count, the values, the snapshot) have 2 s together. They run in one task, and `WaitAsync` with the session's `TimeProvider` ends the wait. The snapshot also gets the time that is left as its own `Timeout`. The exception of a call that is left behind is observed, so it is never an unobserved task exception. The test's cancellation token is not used, because it may have ended already.
- **Errors.** Any exception becomes the `error` of `page`. When the passwords cannot be read, the snapshot is not taken.
- **The page** is the scope's own `Page`. A second page that a test opens is observed only with `ObserveAsync`.
- **The recording.** None of the three calls may be an event of the timeline or a line of the captions. `CallText` leaves out `ariaSnapshot` and `queryCount` today, and a test covers all three.
- With `Output:AriaSnapshots` off there is no call to Playwright and no `url`.

`ObserveAsync` uses the same reading for its locator. A text that a page shows and that is a secret, other than a password field, must be registered with `AddSecret` by the test or page object that reveals it. The admin suite needs no such change now: it records on the mock UI, whose values are fixtures, and its video shows the same text.

### 8. The commands of the CLI suite

New, `src/Platform/Cli.AutomationTests/src/Running/RunObserver.cs`:

```csharp
// Decides which finished runs of a test go into its output model: of runs that repeat one another, only the last.
public sealed class RunObserver(Action<SformResult> observe)
{
    // A finished run: observed at once, or kept back while its flow is inside OnlyLastAsync.
    public void Finished(SformResult result);

    // Runs the action, which calls again before each repetition: that forgets the runs so far. The rest is observed when
    // the action ends, also when it throws. Nested calls hand their rest to the outer one.
    public Task<T> OnlyLastAsync<T>(Func<Action, Task<T>> action);
}
```

It keeps the runs of a flow in an `AsyncLocal`. The runner starts a process in the flow of its caller, so concurrent commands of a test do not mix. A run that finishes after its `OnlyLastAsync` ended goes to the outer one.

**`CliTest`:**
- `Finished = OnFinished`. `OnFinished` returns while `unrecorded` is set. Else it calls `runs.Finished(result)` and then `Record(result)`, which stays as it is. So the recording's terminal still shows every run at once.
- `observe` makes the `CommandOutput`: `CommandLine`, `ExitCode`, `PlainStdOut` and `PlainStdErr`, or `PlainStdOut` as the `Screen` when `IsTerminal`. The texts are whole, so a secret over several lines is found.
- `unrecorded` stays one counter for the whole test. A sign-in would hide a command that runs at the same time, but no test does that.
- `Sform` wraps its body in `OnlyLastAsync` and passes `again` to `RenewExpiredSessionAsync`, which calls it right before the second run. So the refused run is not observed.
- `EventuallyAsync` wraps its loop and calls `again` before each read. So a poll gives its last read.

**What stays as noise:**
- A run that the test itself kills has its output up to a random line.
- The order of concurrent runs in `output.json` is random. The diff goes by name, so it does not show this.
- `ProjectSettingsTests` sets other date formats, which the patterns of [10](#10-settings) do not know.
- Some values have no form of their own: the name of the temporary file of a kept edit, the thumbprint of a new certificate, and ids of 16 or 32 hex digits, such as those of transfers and policy rules. A pattern for them would also hide hashes of content, which a reviewer should see. The first recording on a target shows which of them matter ([Later](#later)).

`CliTargetCheck` has its own runner without `Finished`, so it needs no change.

### 9. The files, the artifacts and the sets

**9.1 Writing.** New, `Models/InputModelFile.cs`, `Models/OutputModelFile.cs` and `Models/ModelTest.cs`: records with `Write()`, and for the output a tolerant `static OutputModelFile Read(string json)` that ignores unknown properties and throws an `InvalidDataException` for another schema. They write indented JSON with the relaxed encoder and with nulls. Every string value is redacted before it is serialized, because the redactor does not know the relaxed form of a secret with `<`, `&` or `'`.

Both files start as in the decided spec, with these changes:

```json
{
  "schema": "42.ui-automation.output.v1",
  "test": {
    "id": "42.Platform.Cli.AutomationTests/…/Schema_Restore(annotation)",
    "class": "_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests",
    "method": "Schema_Restore",
    "displayName": "Schema_Restore(annotation)",
    "variant": "annotation",
    "cases": [{ "id": "489", "system": null }]
  },
  "attempt": 1,
  "layout": null,
  "outcome": "Passed",
  "steps": []
}
```

- `test` has the fields of `timeline.json`, and `variant` from `TestIdentity.Variant` (Phase 4), because the diff needs them.
- `layout` is new and only in `output.json`: `desktop` or `phone` for a test with a page, else `null`.
- In `input.json`, `model.resource` is `Test.ClassName + ".json"`, and `model.value` is the variant as declared, with its placeholders.
- `run` has the fixed fields `runId`, `seed`, `testSeed`, `profile`, `target` (without user info and query) and `user` (the fingerprint, or `null`), and one field for each name of [3](#3-the-names-of-the-target). So the runtime does not name an organization or a project.

**9.2 When.** In `EndCoreAsync`, after `KeepVideoAsync` and before `console.log`, each file in a `TryAsync` of its own. Both are written:
- only for a scope with `Record = true` and with `Output:Enabled`;
- always with `Recording:Enabled`, whatever `Output:Keep` says. `ScopeRecorder.IsRecording` is not the condition, because it is false again at this point;
- else as `Output:Keep` says.

A test whose start failed (`Blocked`) gets them too. A test that was skipped before its scope existed has none.

**9.3 Kinds and names.** `ArtifactKind` gets `InputModel` and `OutputModel` at its end. `AttachTextAsync` refuses the names `input.json` and `output.json` with an `ArgumentException`, because the scope writes them. No test uses them today. The filter at `TestScope.cs:778` gets the two new kinds, and not `Output`.

**9.4 Sets.** `RecordingSetFiles.Input` and `Output` as in the decided spec, declared above `All`, because static properties are set in their order. A set stays complete when its video is there. A published set is never extended, so older sets have no models, and their diff says `new`.

### 10. Settings

New, `UI.Automation.Runtime/src/Settings/OutputSettings.cs` and `OutputNormalizer.cs`:

```csharp
public sealed class OutputSettings
{
    public bool Enabled { get; set; } = true;
    public ArtifactPolicy Keep { get; set; } = ArtifactPolicy.Always;
    public bool AriaSnapshots { get; set; }
    public string AriaRoot { get; set; } = "main";
    public int MaxLines { get; set; } = 200;
    public int MaxValueLength { get; set; } = 2000;
    public IReadOnlyList<OutputNormalizer> Normalize { get; set; } = [];
}

public sealed class OutputNormalizer
{
    public string Pattern { get; set; } = string.Empty;
    public string Replacement { get; set; } = string.Empty;
}
```

- **Layers.** `Output:Normalize` resolves like `Users:Pool`: the highest layer that gives an entry gives the whole list. A merge by index would mix the patterns of two layers. An empty list in a higher layer does not clear a lower one.
- **Checks** (`SettingsValidator`): both limits at least 1, `AriaRoot` not empty, each `Pattern` not empty and a valid expression. The message names the entry, for example `Output:Normalize:1:Pattern`.
- `SettingsRedaction.Describe` shows the section too.

**The CLI suite** (`testsettings.json`, because it keeps outputs in every profile):

```json
"Output": {
  // sform prints times without a T, and dates alone. A date that a test sets itself is hidden too: its check compares it.
  "Normalize": [
    { "Pattern": "\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}(:\\d{2}(\\.\\d+)?)?( ?(Z|[+-]\\d{2}:\\d{2}))?", "Replacement": "<time>" },
    { "Pattern": "(?<![\\d-])\\d{4}-\\d{2}-\\d{2}(?![\\d-])", "Replacement": "<date>" },
    // The id of the leased user's account in AuthKit. An account of Entra ID is two GUIDs, which <guid> covers.
    { "Pattern": "\\buser_[0-9A-Z]{26}\\b", "Replacement": "<account>" },
    // The version of sform, for example 1.0.3.14964 (1.0.3+3a742140f0).
    { "Pattern": "\\d+(\\.\\d+){1,3} \\([^)\\s]+\\+[0-9a-f]{7,40}\\)", "Replacement": "<version>" }
  ]
}
```

The account's id is in the output of `sform account`, in JSON answers and in an argument of `sform account points grant`. The version changes in every commit, so the comparison of two runs of one commit does not show it.

**The admin suite** (`testsettings.recording.json`):

```json
"Output": {
  // The admin UI has no main landmark, and its dialogs and toasts are children of body.
  "AriaRoot": "body",
  // A grid row has five lines: 50 rows with the navigation are more than the default 200.
  "MaxLines": 500,
  "Normalize": [
    { "Pattern": "-----BEGIN PUBLIC KEY-----[\\s\\S]+?-----END PUBLIC KEY-----", "Replacement": "<public-key>" },
    { "Pattern": "[A-Za-z0-9_-]{300,}", "Replacement": "<key>" }
  ]
}
```

The two patterns are the RSA keys that some tests generate. The measurement ([16](#16-the-measurement-before-the-snapshots-are-on)) adds more patterns when it finds noise, and then `"AriaSnapshots": true`.

### 11. The diff

All in `UI.Automation.Runtime/src/Models/Diff/` (new).

**11.1 The comparison:**

```csharp
public static class OutputModelDiff
{
    public static OutputDiff Compare(OutputModelFile before, OutputModelFile after);
}

public sealed record OutputDiff(IReadOnlyList<OutputChange> Changes)
{
    public bool Same => Changes.Count == 0;
}

// Observation null: the step itself. PreviousObservation: the old name of a renamed command. Path: the value inside the
// observation, such as $.stdout; null for a whole step or observation. Before and After: lines of text.
public sealed record OutputChange(OutputChangeKind Kind, string Step, string? Observation, string? PreviousObservation, string? Path, IReadOnlyList<string> Before, IReadOnlyList<string> After);

public enum OutputChangeKind { Added, Removed, Changed }
```

- **Steps** pair by the case step and its occurrence, so the second step 2 pairs with the second step 2. A step without a number pairs by its title and occurrence.
- **Observations** pair by name. In one step, the `command` observations that are left pair when their leading words are equal, in their order. The leading words are the words up to the first that is not `[a-z][a-z-]*`. A ` #n` at the end does not count. So `sform story set rst.common` and `sform story set <rst>` pair.
- **Values** compare property by property. An array is one change with its elements as lines: a string as it is, anything else as compact JSON. So an inserted object does not move every element after it. A stream that is missing counts as an empty array.
- **A step or observation that is added or removed** is one change.

**11.2 The Markdown** (`OutputDiffMarkdown.Render(OutputDiffReport report)`). A test looks like this:

````markdown
<details><summary><code>SchemaRestoreTests.Schema_Restore</code> (annotation) · case 489 · 1 change</summary>

Compared with `case-489-20261214-1a2b3c4-annotation`.

**Step 2** · `sform story schema annotation restore <rst> --version 1 -f` · `$.stdout`

```diff
- Restored v1 of the schema for '<rst>' as v3.
+ Restored version 1 of the schema for '<rst>' as v3.
```

</details>
````

- Every name from a test or a product is in a code span, or is HTML-encoded inside `<summary>`. GitHub hides `<rst>` elsewhere. A fence is longer than any run of backticks in its content.
- The lines come from a longest common subsequence, with 3 lines of context. A change shows at most 40 lines, and a test at most 20 changes, each followed by `… and n more`.
- The whole text has at most 40,000 characters. The tests that no longer fit are one line each with their count of changes, and after that a last line with their number. The limit is below GitHub's 65,536 characters because the description also has the table, the gaps of the reviews and the author's text.

**11.3 The base:**

```csharp
public enum CommitAncestry { Unknown, Ancestor, NotAncestor }

public interface ICommitAncestry
{
    CommitAncestry Of(string commit, string head);
}

// Whether the change of a commit is in the history of head: as the commit itself, or as its copy after a rebase. git: runs
// git with the arguments and returns the exit code and the standard output; the git of the repository when null.
public sealed class GitCommitAncestry(string repository, Func<IReadOnlyList<string>, (int ExitCode, string Output)>? git = null) : ICommitAncestry;
```

`GitCommitAncestry` asks git in two steps:
1. `git merge-base --is-ancestor <commit> <head>`: 0 is `Ancestor`. 1 leads to step 2. Any other code is `Unknown`, for example 128 for a commit that git does not know.
2. `git cherry <head> <commit> <commit>^`: a line that starts with `-` means that the same change is in the history of `head` under another id, so it is `Ancestor`. A line with `+`, or no line, is `NotAncestor`. Any code but 0 is `Unknown`, and so is an exception, for example when git is not installed.

Tried with real commits of this repository: `3a6b6db` gives `-`, in 0.1 s. A commit that was changed again before its merge gives `+`. Its recording is not a base, and an older one takes its place.

**The point in the history.** The ancestry is asked for the commit where the branch starts, not for the head. A pull request may record a test twice, for example after a review. The second table must still show all changes of the pull request, so its own first recording is no base. On `main` this commit is the head itself.

The base of a test, a variant and a case is the newest complete set
- of the same variant (`RecordingSet.Variant`, Phase 4; a set without a variant is not the base of a variant);
- with an `.output.json` whose `layout` is the head's;
- whose commit is not the head's own and not `local`;
- whose commit is in the history of `OUTPUT_DIFF_SINCE`, or of the head without this variable.

Without a known ancestor it is the newest set of unknown ancestry, with the note `the base is not known to be on this branch's history`. Without any set, the test is `new`. When the case has sets but none qualifies, it is `new` too, with the note `the case has recordings, but none is a base for this run`. The conditions that need no file come first, so the output models of few sets are downloaded.

**11.4 The report:**

```csharp
public sealed record OutputDiffReport(string Head, IReadOnlyList<OutputDiffEntry> Tests)
{
    // Reads the variables below, compares, and writes output-diff.json and output-diff.md. What cannot be read is a note
    // of its test. Throws only for a missing OUTPUT_DIFF_ARTIFACTS, OUTPUT_DIFF_HEAD or OUTPUT_DIFF_OUTPUT.
    public static Task<OutputDiffReport> RunAsync(IFileSystem fileSystem, Func<CaseSystem> caseSystem, ICommitAncestry ancestry, Func<string, string?> variable, CancellationToken cancellationToken = default);
}

public sealed record OutputDiffEntry(string Test, string? Variant, string? Case, string? Layout, OutputDiffStatus Status, string? Base, string? Note, OutputDiff? Diff);

public enum OutputDiffStatus { Same, Changed, New, Unread }
```

| Variable | Meaning |
|---|---|
| `OUTPUT_DIFF_ARTIFACTS` | The artifacts folder of the run |
| `OUTPUT_DIFF_HEAD` | The commit of the run |
| `OUTPUT_DIFF_OUTPUT` | The folder for the two files |
| `OUTPUT_DIFF_SINCE` | Optional: the commit where the branch starts ([11.3](#11-the-diff)). The head when missing |
| `OUTPUT_DIFF_BASE` | Optional: an artifacts folder of another run as the base. Then no case system, no commit and no network is used |

- **The head.** Every `output.json` below the folder, found by its name, because paths in `results.jsonl` may be a container's. Of the attempts of one test id and layout, the highest that passed. A test that did not pass is left out, because it has no published set.
- **The cases** are the links of the test for the case system, in its canonical id (`CaseSystem.CanonicalCaseId`). In the folder mode, a test pairs by its id and layout, and `Case` is its first link.
- `Test` is `<Class>.<Method>`, as in `RecordingSelection.NameOf`.

`output-diff.json` has the schema `42.ui-automation.output-diff.v1`:

```json
{
  "schema": "42.ui-automation.output-diff.v1",
  "head": "3a742140f0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5",
  "tests": [
    { "test": "SchemaRestoreTests.Schema_Restore", "variant": "annotation", "case": "489", "layout": null,
      "status": "changed", "changes": 1, "base": "case-489-20261214-1a2b3c4-annotation", "note": null }
  ]
}
```

**11.5 The suites.** Each gets `OutputDiffUpdate`, a test with `[Explicit]` and `[Unreported]` that calls `RunAsync`. It is in `Narration/` with the category `Narration` in the admin suite, and in `Coverage/` with the category `Coverage` in the CLI suite, beside `TestinyCaseExport`, whose way to load the settings of the profile `recording` it uses.

**11.6 `Record-Tests.ps1`:**
- The five variables join `$scriptVariables`. `OUTPUT_DIFF_ARTIFACTS` is `$run/artifacts`, `OUTPUT_DIFF_HEAD` is `$commit`, and `OUTPUT_DIFF_OUTPUT` is `$run`. `OUTPUT_DIFF_BASE` is the caller's, for the measurement. `OUTPUT_DIFF_SINCE` is `git merge-base $Base HEAD`, and is left out when that fails. `-Base` is `origin/main` by default. For a branch on top of another branch, the author gives that branch.
- After the `finally` of the runs and before the table, a new step runs `dotnet run --no-build -c Release --project $project -- --treenode-filter '/*/*/OutputDiffUpdate/*' --results-directory (Join-Path $run 'output-diff')`. `UITESTS_PROFILE` is not set, so the tool takes the profile `recording`, as the selection does. The variables are restored after it with `Restore-CallerEnvironment`.
- The key of the run is gone after the `finally`. So the tool reads the key of the user secrets, or in the pipeline the caller's variable. Without a key every test is `not compared`.
- The script reads the two files only when they exist. A failure is a warning and never sets `$failed`.
- The header of the script and the comment `7. The report` name the new step.
- The table gets the column **Output**: `same`, `n changes`, `new`, or `not compared` for `unread`. The cell is empty without an entry. The entry is found by test, variant and case.
- After the gaps, the text of `output-diff.md` follows under **Changes of the output**. It is left out when no test changed.

**11.7 `Platform.Cli.AutomationTests.yml`:** with `record`, after the block `### Recordings` and in the same step. This step has the Testiny key and the id of the project.

```bash
env -u UITESTS_PROFILE -u UITESTS_Target__BaseUrl TUNIT_DISABLE_GITHUB_REPORTER=true \
  OUTPUT_DIFF_ARTIFACTS="$results/artifacts" OUTPUT_DIFF_OUTPUT="$results" OUTPUT_DIFF_HEAD="$GITHUB_SHA" \
  OUTPUT_DIFF_SINCE="$(git merge-base origin/main "$GITHUB_SHA" || true)" \
  dotnet run --project "$PROJECT" -c Release --no-build -- --treenode-filter '/*/*/OutputDiffUpdate/*' || true
```

- Without the target no session starts. Without `TUNIT_DISABLE_GITHUB_REPORTER`, TUnit would write a second summary of its own.
- `|| true` is needed, because the step runs with `set -e` here. `$code` stays the exit code of the tests.
- When `$results/output-diff.md` exists, the summary gets the heading `### Changes of the output` and its text.
- The block runs after the masking of the results, so the head's files are masked already. The base comes from Testiny. The library redacted it when it wrote it.
- The checkout has the whole history (`fetch-depth: 0`), which both git commands need. An empty `OUTPUT_DIFF_SINCE` counts as missing.

### 12. The player's Model tab

As in the prototype: `docs/42for.net/public/tools/recording-player/` (`recording-set.js`, `player.js`, `index.html`, `player.css`) and `docs/42for.net/test/recording-player.test.mjs`. The variant in the names of sets, in the label of a listed set and in `tools/recording-player-server.mjs` belongs to Phase 4.

- **`recording-set.js`:** the suffixes and artifact names of the two files; `readInput` and `readOutput`, which refuse another schema; and the pure `modelOf(input, output)`. `modelOf` returns text only: the model as declared, the placeholders, the facts of the run, and for each step its observations with their parts. A kind that the page does not know is shown too.
- **`groupFiles`** leaves out a set of only the two models when another set has more. Every test of a run has the two files, also a test that was not recorded.
- **The facts of the run.** The prototype names the organization, the project and the view. That changes: the library's own fields have labels (`Run`, `Seed`, `Seed of the test`, `Profile`, `Target`, `User`), and any other field shows its name with a capital first letter.
- **`player.js`:** the tabs are one list, `['steps', 'review', 'model', 'log']`. The tab is hidden without a model. Each value is a text node, never HTML. Each observation is a `<details>`. The title of a step moves the video to that step, because the steps' `index` is the timeline's.

### 13. What leaves the machine

The repository is public, and so are the artifacts of its workflows.

| Place | `input.json` | `output.json` | Why |
|---|---|---|---|
| The artifact of a failed CLI run | Kept | Kept | It holds what `sform-<n>.txt` holds, which is uploaded today with every known secret masked. The step that masks secrets reads every text file, so also these two |
| The artifact of a failed admin run, mock UI | Kept | Kept | The user and the data are fixtures |
| The artifact of a failed admin run, deployed target | Kept | **Removed** with the traces | A page may show a value that no code registered as a secret |
| Testiny, a failed test's attachments | Kept | Kept | The project is private, and a failure is where the files help |
| Testiny, a published set | Kept | Kept | The set's video shows the same |

`output-diff.md` and `output-diff.json` are public too: in a job summary, in a pull request's description, and in the artifact of a failed CLI run. They have lines of `output.json` only: of the mock UI in the admin suite, and of the redacted output of `sform` in the CLI suite.

The comments of both workflows say so. The CLI workflow deletes `timeline.json`, `review.json` and `recording.*` by their exact names today. The TRX report copies the files of a retried test with a number, such as `recording_1.webm`, so the list also gets the numbered names. In the admin workflow, the step `Keep the traces private` also deletes `output.json` and `output_*.json`, for the same reason. The step is then called `Keep the traces and pages private`. It runs only without `use_mock_ui`, as today. The journeys keep their `output.json`, because it has no snapshot of a page ([Journeys](2026-12-21%20Journeys.md)).

### 14. Existing behaviour that changes

- With the default settings, every test of both suites leaves a folder with two files. The comment in `Artifacts/ArtifactCollector.cs:14` ("a passing test without artifacts leaves none") says so then.
- The TUnit result of each attempt gets two more attachments.
- `Observe` and the files cost no call to the product or the browser. The snapshots cost up to 2 s per step, and about 40 ms in the probe.

### 15. The pilot and the example

**The CLI suite: `SchemaRestoreTests`.** The JSON file, the record and the steps are as in section 10 of the decided spec. Details:
- `SchemaVersions(JsonObject V1, JsonObject V2)` is a record in a new file, `Tests/Schemas/SchemaVersions.cs`.
- The method's parameter becomes `declared`:

```csharp
await CreateDisposableProjectAsync();
var rst = Placeholders.Set("rst", CliData.ResponsibilityKey());
if (declared.Kind != SchemaKind.Annotation)
{
    Placeholders.Set("unt", CliData.UnitKeyOf(rst));
}

var model = Fill(declared);
var target = SchemaTarget.Of(model.Kind, rst);
```

- `SchemaTarget` keeps `Noun` and `Subject`. The annotations, the address and the configured annotation come from the model.
- The configuration is written as `-x <name>=<value>` for each top-level property, whose value must be a scalar. A comment says so.
- The checks do not change. `ShouldPrintSchema` gets `model.Schemas.V1.ToJsonString()`.
- The array form of a method stays valid, so `CoverageRulesSelfTests` (lines 530–549) stays as it is. The catalogue check binds every variant without a target. The placeholders are plain strings there.

The real names of the target are `cli-tests`, `automation` and `default`, and every command ends with `-p <key> -v <view>`. So an observation is called `sform story schema annotation restore <rst> --version 1 -f -p <organization>.<disposable-project> -v default`. It is cut and gets its hash when it is over 120 characters.

**The admin suite: one `ObserveAsync`.** `BulkCreate_CompactLines_CreatesMissingAncestors` (case 18, `Tests/Annotations/AnnotationBulkCreateTests.cs:74`) observes the list at the end of step 6, after its check of the count: `await ObserveAsync("annotations", items)`, with `AnnotationGrid` or `AnnotationList` by the width, as line 33 of the file does. The test of case 2 is not used, because the guide's chapter 03 shows it whole. The changed test needs a new recording.

### 16. The measurement before the snapshots are on

On this machine, after the diff exists and with the work committed:

1. Record the area Annotations twice, 34 tests, with `UITESTS_Output__AriaSnapshots=true`: `pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview -Selection Area -Area Annotations -Force`.
2. Compare the two `artifacts` folders: set `OUTPUT_DIFF_BASE` to the first one before the second recording. Every change is noise.
3. For each cause: a placeholder when it is a generated value, else a pattern in `Output:Normalize`, else a wait in the test when the step ends before its result shows. Then repeat 1 and 2.
4. Record once more without snapshots, and compare the durations in `results.jsonl`.

`"AriaSnapshots": true` goes into `testsettings.recording.json` when the two runs have no difference, or the review names each one that is left with its reason, and when the snapshots add at most 10 % to the time of the area's tests. Else the setting stays off, and the review says why.

### 17. The order of the work and the files

The signatures of sections 3, 4, 6, 7, 10 and 11 are the contract between two implementers. **(a)** builds the libraries and the player. **(b)** builds the suites, the script and the workflows. (a) first commits the new public types and settings with their tests (steps 1 to 3). From then on both work at the same time.

**(a) The libraries**, `src/Libraries/Testing/`, and the player:

| Step | File | Change |
|---|---|---|
| 1 | `UI.Automation.Runtime/src/Scenarios/ScenarioModelParser.cs`, `ScenarioVariant.cs` | Section 2.1 (`ModelHash` is there from part 2). `BindOptions` and `Child` become internal |
| 1 | `UI.Automation.Runtime/src/Models/PlaceholderMap.cs`, `JsonStrings.cs` (new) | Section 4. `JsonStrings` is the one internal walk over the strings and property names of a JSON document, for filling, redacting and normalizing |
| 1 | `UI.Automation.Runtime/src/Settings/OutputSettings.cs`, `OutputNormalizer.cs` (new), `UiAutomationSettings.cs`, `UiAutomationSettingsLoader.cs`, `SettingsValidator.cs`, `SettingsRedaction.cs` | Section 10 |
| 2 | `UI.Automation.Abstractions/src/ArtifactKind.cs`, `RecordingSetFiles.cs` | Section 9 |
| 2 | `UI.Automation.Runtime/src/Models/OutputModel.cs`, `CommandOutput.cs`, `OutputStep.cs`, `ModelTest.cs`, `InputModelFile.cs`, `OutputModelFile.cs`, `AriaSnapshots.cs` (new) | Sections 6, 7 and 9 |
| 2 | `UI.Automation.Runtime/src/IUiAutomationSetup.cs`, `AutomationSessionOptions.cs`, `AutomationSession.cs` | Section 3 |
| 3 | `UI.Automation.Runtime/src/TestScope.cs`, `TestScopeOptions.cs`, `Artifacts/ArtifactCollector.cs` | Sections 4, 7 and 9 |
| 3 | `UI.Automation.Runtime.TUnit/src/AutomationTest.cs`, `JsonModels.cs` | `Placeholders`, `Fill`, `Observe`, `ObserveAsync`, the variant, `CompleteStepsAsync` before the clean-up. The message for a class without models (`JsonModels.cs:57`) names both forms |
| 4 | `UI.Automation.Runtime/src/Models/Diff/` (new): `OutputModelDiff.cs`, `OutputDiff.cs`, `OutputChange.cs`, `OutputChangeKind.cs`, `LineDiff.cs` (internal), `OutputDiffMarkdown.cs`, `ICommitAncestry.cs`, `CommitAncestry.cs`, `GitCommitAncestry.cs`, `OutputDiffReport.cs`, `OutputDiffEntry.cs`, `OutputDiffStatus.cs` | Section 11 |
| 5 | `docs/42for.net/public/tools/recording-player/recording-set.js`, `player.js`, `index.html`, `player.css` | Section 12 |
| 5 | `UI.Automation.Runtime.TUnit/src/RunPlanFactory.cs` (from Phase 4) | The field `model` |

**(b) The suites**, `src/Platform/`:

| Step | File | Change |
|---|---|---|
| 1 | `Cli.AutomationTests/src/Running/RunObserver.cs` (new) | Section 8. It needs nothing of (a) |
| 2 | `Automation.Shared/src/PlatformTargetSettings.cs`, `UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs`, `Cli.AutomationTests/src/CliAutomationSetup.cs` | The names of the target |
| 2 | `Cli.AutomationTests/src/Data/CliData.cs`; `UI.Admin.AutomationTests/src/Data/PlatformData.cs`, `PlatformTest.cs` | The generators register |
| 2 | `Cli.AutomationTests/src/CliTest.cs`, `CliTest.SignIn.cs`, `CliTest.Projects.cs`; `UI.Admin.AutomationTests/src/PlatformTest.Helpers.cs` | The observer, the folders, `<disposable-project>` |
| 2 | `Cli.AutomationTests/src/Access/DeviceCodeSignIn.cs`, `Tests/SignIn/DeviceCodeSignInTests.cs` | `<user-code>` |
| 2 | `Cli.AutomationTests/src/testsettings.json`; `testsettings.recording.json` of both suites | The patterns, the seed, `AriaRoot`, `MaxLines` |
| 3 | `Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.cs`, `SchemaRestoreTests.json`, `SchemaRestoreModel.cs`, `SchemaVersions.cs` (new) | The pilot |
| 3 | `UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationBulkCreateTests.cs` | The one `ObserveAsync` |
| 4 | `UI.Admin.AutomationTests/src/Narration/OutputDiffUpdate.cs`, `Cli.AutomationTests/src/Coverage/OutputDiffUpdate.cs` (new) | Section 11.5 |
| 4 | `UI.Admin.AutomationTests/scripts/Record-Tests.ps1` | Section 11.6 |
| 4 | `.github/workflows/Platform.Cli.AutomationTests.yml`, `Platform.UI.Admin.AutomationTests.yml` | Sections 11.7 and 13 |
| 5 | `UI.Admin.AutomationTests/src/testsettings.recording.json` | The measurement, then `AriaSnapshots` |

Phase 5 later moves the disposable project into a step class, and Phase 6 moves the runner with `RunObserver`. Neither changes what this spec registers and observes.

### 18. Docs

An excerpt of the guide changes in the commit that changes its source, because `GuideExcerptTests` compares them. This work has no phase number, so the guide gets no sketches of it.

By (a):
- **The reference** (`docs/Libraries/Testing/UI.Automation/readme.md`): "Variants from JSON models" (the two forms, `$shared`, data and not expectations, the new problems; `ModelHash` is there from part 2); a new section "Input and output models" after it (the files, placeholders, `Fill`, `Observe`, `CompleteStepsAsync`, the diff and its base); a new `### Output` in the settings, which says that a recorded attempt keeps both files; the setup's new member; the members of a test; the files of a set and the player's tab. The copied sample of `SchemaRestoreTests.json` changes too.
- **The guide:** 01 (the excerpts of `ArtifactKind` and `BeginUiTest`; that of the test of `AttachTextAsync` stays as it is), 09 (the two files, the excerpt of `RecordingSetFiles.All`, the Model tab), 14 (reading the diff of a pull request, and `input.json` first for a failed attempt), 16 (the new messages), and the index in `guide/readme.md`.
- **[tholistic.md](../tholistic.md)**, **[tholistic-plan.md](../tholistic-plan.md)** (the roadmap's row "Input and output models" without a number, and the paragraph that says the models are not a phase yet) and **[tholistic-contract.md](../tholistic-contract.md)** (what exists now).
- **The package readmes** of `Abstractions` and `Runtime`.

By (b):
- **The guide:** 05 (the names a generator registers, the fixed seed of recordings, and the excerpts of `PlatformTest.PlatformData`, `PlatformData.KeyValueKey` and `PlatformTest.CreateDisposableProjectAsync`), 07 (the marker becomes `SchemaRestoreTests.json#$.Schema_Restore.$variants[0]`), 10 (shared data, placeholders, `Fill` once per record, naming keys that a test generates concurrently, and the excerpts of `SchemaRestoreModel`, `SchemaRestoreTests.json` and `SchemaTarget.Of`). The other chapters have no excerpt that changes.
- **The suites' pages:** `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` (the column Output, the section under the table, the files) and `docs/Platform/Cli.AutomationTests/automation-tests.md` (the pilot's sample, the files, what is observed, the job summary).
- **`docs/github/workflows.md`:** the summary of `Platform.Cli.Recordings`, and what the artifacts hold.
- **`CLAUDE.md`:** the line of `Testing/UI.Automation.*`, and the pull request routine's table.

### 19. Tests

**(a) `UI.Automation.Abstractions/test`:** the order of `All` with the two new kinds before the cast and the video last (`RecordingSetTests.cs:10`), and the two files in the lists of `RecordingStoreSetsTests.cs:21`. The same lists in `UI.Automation.Reporting.Repository/test/RepositoryRecordingPublisherTests.cs:53`.

**(a) `UI.Automation.Runtime/test`**, new:
- **The parser:** each problem of 2.1, the merge and its order. The hash of a variant with `$shared` equals the hash of the same model written out. The other tests of the hash come with part 2.
- **`PlaceholderMap`:** a name from `Set` replaces the automatic one, and the next number stays; two names from `Set`; a name set twice; a value under 4 characters; `default`; a target's name inside a word; the longest value first; one pass (a target called `project` does not touch `<disposable-project>`); property names, and two that become equal; an unknown name logged once; `Fill(JsonNode)` refused; the angle brackets refused.
- **`OutputModel`:** a secret and a name registered after the observation; a step and a command after `Close`, without a warning; names cut with a hash that is the same in two runs; ` #2`; one line and two lines as arrays; the limits and `truncated`; a value that throws, a cycle, `null`; an `ILocator` and a `Task` refused; nothing with `Enabled` off.
- **The settings:** the list of the highest layer wins whole; each check; the section in `Describe`.
- **The session:** the names of the setup become placeholders and fields of `run`; a wrong name fails the start.
- **The scope with a mocked page:** the order of the calls (snapshot, end of the group, next group); the snapshot of the preparation; `CompleteStepsAsync` twice, and before `EndAsync`; `body` when the count is 0; a masked password (spaces and line breaks, `\` and `"`, a value of three characters); a snapshot that fails or hangs; no call at all while snapshots are off. The three calls of a snapshot give no event of the timeline (`CallText`).
- **The files:** after a passed, a failed and a blocked attempt; `Keep: OnFailure` with and without recording; `Record = false`; the two names refused by `AttachTextAsync`; the submission of a recording has both kinds and no attached text.
- **The diff:** steps by number and occurrence; a line changed; a renamed command; a literal key as an argument; an inserted object; the same model. **The base:** an ancestor before a newer set of another branch, the first recording of the same pull request with `OUTPUT_DIFF_SINCE`, unknown ancestry with its note, another variant, another layout, the head's own commit, `local`, a set without an output model, and `new` with and without its note. **`GitCommitAncestry`** with a fake `git`: 0; 1 with a line `-`; 1 with a line `+`; 1 without a line; 128; an exception. **The report:** the folder mode, the highest passed attempt, a source that throws. **The Markdown:** `<rst>` in code, a fence inside the content, each limit.

**(a) Existing tests that change:**

| Test | Change |
|---|---|
| `TestScopeWithoutBrowserTests.cs`, lines 85, 89, 120 and 201 | `Output:Enabled` off in the class's settings, because they are about other things. Line 120 is an excerpt in the guide's chapter 01 and stays as it is |
| `Recording/TestScopeRecordingTests.cs`, lines 65–72, 160 and 181 | The two files join the lists |
| The same, lines 195 and 352 | The submission has the two files |
| The same, lines 48–64, 148–156, 261 and 290 | Must pass unchanged: no new call while snapshots are off, and no files with `Record = false` |
| `Scenarios/ScenarioModelsParseTests.cs`, lines 65, 66 and 220 | The new messages. Line 63 is about the root object and stays |
| `UI.Automation.Runtime.TUnit/test/AutomationTestTests.cs` | The new parameter of `CreateScopeOptions` |

**(a) The player** (`docs/42for.net/test/recording-player.test.mjs`): the tests of the prototype for the two files, `modelOf`, and `groupFiles`, and one for a field of `run` that the page does not know.

**(b) The CLI suite's self tests:**
- `RunObserverSelfTests.cs` (new): a run is observed; only the last read of a poll; the refused run is forgotten; a poll that throws; nested calls; two flows at the same time; a run that ends after its poll.
- `ModelSelfTests.cs` (new): the pilot's three variants bind and fill without a target, with no `<` left; `CliData` registers each kind of the table; the four patterns of `testsettings.json` on lines that sform prints; a secret registered after a run is not in the built model.

**(b) The admin suite's checks:** `Narration/OutputDiffUpdateTests.cs` (new): the report over recordings in memory, as `RecordingFreshnessTests` does; the two patterns of the recording profile on a generated PEM key and JWK; `PlatformData` registers each kind of the table.

**By hand:** the measurement of [16](#16-the-measurement-before-the-snapshots-are-on). In the browser, the Model tab with one real preview of each suite's kind that this machine can make.

**Done when:**
- the unit tests of the libraries, the checks and self tests of both suites and `npm test` of the player pass, and so do `actionlint` and PSScriptAnalyzer on the changed files;
- a preview of the area Annotations has `input.json` and `output.json` for each test, and its report has the column Output;
- a second preview of the same commit, compared with the first, has no change, or the review names each that is left;
- `testsettings.recording.json` of the admin suite turns the snapshots on, or the review says why not.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-20 | The models, their files, the diff and the pilot | [The decided spec](2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md#decisions) |
| 2026-12-20 | A changed output | It is shown and never fails a test (decision 12 of [the plan](../tholistic-plan.md#decisions)) |
| 2026-12-21 | The place in the work | Part 3, after the plan of a run and the recording tools ([the umbrella plan](2026-12-21%20tHolistic%20Phases%204%20to%206.md#3-the-order)) |

Choices of this spec, open to review. The table of [section 1](#1-the-corrections-in-one-table) has the reasons of the others:

| Choice | Why | The alternative |
|---|---|---|
| The setup gives the target's names | The libraries stay free of the Platform's words | Fixed properties `Organization`, `Project` and `View` in the runtime |
| Whole tokens for the target's names, and never `default` | They are ordinary words. A wrong replacement makes an output hard to read | Replacing them everywhere, or not at all |
| Observations stay raw until the end | One value has one name in all steps, and a late secret is hidden everywhere | Applying the rules at each call, and a second time for secrets |
| The last snapshot before the clean-up | It shows what the test left. The clean-up navigates and restores settings | A step "Clean-up" of its own |
| `CommandOutput` instead of `TerminalRun` | A secret over several lines is found in a whole stream, and the type says whether there was a screen | A flag in `TerminalRun`, with the streams put together from single lines |
| Only the last read of a poll | How often a poll reads depends on time. Its last read is what the test checks | Every read, or a pattern in the diff that ignores ` #n` |
| `<user>` is the display name | E-mail addresses are masked before the placeholders apply, so they cannot be one | Placeholders before `Redact`, which could show a part of a secret |
| The base also by `git cherry`, in the history of the point where the branch starts | Pull requests are merged by rebase, and a second recording of a pull request must still show all its changes | The ids of commits only, as in the decided spec. Then the base is the last recording made on `main`, or none |
| A fixed seed in the recording profiles | The words of titles and documents repeat, without a placeholder for each. The run's id keeps names unique | A placeholder for each generated text, or a pattern for every token with the run's id |
| `body` as the admin suite's root | Dialogs and toasts are part of what the user sees, and there is no `main` | A `main` landmark in the admin UI, which is a change of the product |
| `layout` in `output.json` | The same test on a phone shows another page, and a folder of artifacts may have both | The layout from the profile's name |
| `output.json` of a deployed target's pages is not uploaded in public | Nobody can say in advance which page shows a secret | Keeping it, with a rule that page objects register what they reveal |
| 40,000 characters for the diff | It shares a pull request's description with the table and the text of the author | Up to GitHub's limit |
| At most 10 % more time for the snapshots | A recording is made for each pull request | No limit, only a report of the time |

## Later

- **A CLI recording twice at one commit**, to find the noise that reading the code did not show, and to see which ids of [8](#8-the-commands-of-the-cli-suite) need a pattern. The CLI pool has no passwords on this machine. The command is in the pull request.
- **Display names in the CI pool.** When the workflow's variables give the pool, they give no display names, so an output that prints the user differs with the lease.
- **The review of recordings** gets the observations as evidence, as the decided spec says. The model is built after the review today.
- **HTTP and MCP observations** come with Phase 6.
- **A longer wait for a quiet page**, such as two equal snapshots in a row, only when the measurement shows that steps end too early.
