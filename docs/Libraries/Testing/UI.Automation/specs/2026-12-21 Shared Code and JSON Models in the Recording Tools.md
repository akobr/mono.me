# Shared Code and JSON Models in the Recording Tools

> **Status:** plan, before implementation. It is part 2 of [tHolistic: Phases 4 to 6](2026-12-21%20tHolistic%20Phases%204%20to%206.md), which sets the scope and the order. It closes the item "The admin suite's JSON models" of Phase 1 ([Scenario Models as Data](2026-12-19%20Scenario%20Models%20as%20Data.md#later), Later) and the requirement of Phase 5 that a change of a shared step selects the tests that use it. Linear: [424-433](https://linear.app/424fun/issue/424-433). The choices this spec makes are in [Decisions](#decisions).

## Problem

Four tools around the admin suite read the source of its tests: the narration checks, the case snapshot, the recording selector and the freshness check of the recordings. They have three gaps.

- **They do not see shared code.** The selector compares only `src/Platform/UI.Admin.AutomationTests/src`. A change in `src/Platform/Automation.Shared/src`, which both suites use, selects no test. Phase 5 puts more steps there, and Phase 6 moves the page objects into a shared project.
- **They find the users of a changed member by its simple name.** This is wrong in both directions. A test that reaches a member through a helper is missed, and a test that calls another member of the same name is taken. In commit `755b3d8f3`, which gave locators a description, today's rule misses 97 tests. In commit `7851c583f` it takes 120 tests too many. A move of a file looks like a change of all its members.
- **They do not see JSON models.** A variant, its `$case` and its JSON escape all four tools, so a guard forbids models in the suite.

The published recordings show the result: a recording can show old steps, and nobody is told.

## Current State

`S` is `src/Platform/UI.Admin.AutomationTests/src`.

- **The selector** (`S/Narration/RecordingSelector.cs`). `ProjectFolder` (line 15) is the only folder. `Changed` (lines 65–131) asks git for the changed files of that folder (line 70), keeps the `.cs` files (line 72), and compares each file with its version at the merge base. In `Tests/` it compares the tests by `<Class>.<Method>` and source hash. In every other folder except `Narration/` and `Checks/` it compares the members by simple name (`TestNarration.MemberHashes`, lines 102–105), and takes each test whose method holds one of the names (`NarratedTest.Identifiers`, lines 109–116). The comment at the top says that this "may take a test more than needed, never one less". That is not true: a member that a test reaches through `PlatformTest` or through another page object has no name in the test's method.
- **What is lost today**, measured over the 2,729 declarations that are not tests: 861 select no test although tests reach them. 430 are members of page objects and helpers, 241 are helpers in `Tests/`, 167 are the headers of types, and 23 are in `Automation.Shared`.
- **Helpers of a test class** are not compared at all, because the files in `Tests/` are read for their test methods only.
- **A rename.** `git diff --name-only` names only the new path of a renamed file, so the old members are not found and every member of the file counts as new.
- **The text that git gives** differs from the working tree on Windows. The checkout has `\r\n` and `git show` gives `\n`, so a string literal over several lines looks changed. The output of git is read in the code page of the console, so a literal with `…` or `é` looks changed too, unless `dotnet run` has set UTF-8. A comparison of every unchanged file with its own commit found 18 changed members for the first reason and 46 for the second, 20 of them tests.
- **The source hash** (`S/Narration/TestNarration.cs`, `SourceHashOf`, lines 123–131) covers the test's method, the class's `[TestCase]` and `[PhoneOnly]` attributes and the class's constants that the method uses. A recording keeps it in its `timeline.json`. 249 tests link a case, and their published recordings have this hash.
- **The freshness check** (`S/Narration/RecordingFreshness.cs`, `CheckAsync`, lines 53–75) reads the newest complete set of a case and compares its `sourceHash` with the test's. A test that was selected because a page object changed has the same hash as before, so the check calls its old recording current.
- **The commit of a recording.** The routine records on the branch of a pull request. The merge rebases the branch onto `main`, so its commits get new ids, and the branch is deleted. After that, git does not know the commit of the recording any more.
- **The narration checks and the snapshot** (`S/Narration/NarrationChecks.cs`, `CaseStepsSnapshot.cs`, `CaseStepsSnapshotUpdate.cs`) know one test per method and its `[TestCase]` links. `SnapshotCases` compares the test's name with the snapshot's (line 71).
- **The guard** (`S/Checks/ScenarioModelsTests.cs`, line 28) fails while a class has embedded models or a source names `JsonModels`. `S/UI.Admin.AutomationTests.csproj` embeds no JSON. The CLI suite's project does (`src/Platform/Cli.AutomationTests/src/Cli.AutomationTests.csproj`, line 65).
- **The regex check** (`S/Checks/RegexOptionsTests.cs`, lines 17–21) has a list of its own: the suite and `Automation.Shared`.
- **`TestNarrationTests`** has no category. The workflow `Platform.UI.Admin.AutomationTests-checks` selects the categories `Checks` and `Narration`, so it never runs the tests that pin the source hash.
- **The selection file** (`src/Libraries/Testing/UI.Automation.Runtime/src/Recording/RecordingSelection.cs`): an entry has the test `<Class>.<Method>`, its cases, area, source hash, layout, reason, source and line. `Find` (lines 43–47) looks a test up by name and layout.
- **The script** (`src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1`): it stops above `-MaxTests` 25 (lines 256–260), and it finds the result of a test by its method name only (lines 416–417), so two classes with one method name share a result.
- **The workflow** `.github/workflows/Platform.UI.Admin.Recordings-check.yml` runs for `Tests/**`, `Pages/**` and `PlatformTest*.cs` of the suite (lines 15–18).
- **No test runs from a model today**, no method of `Pages/` overrides another, and the two source folders declare no interface.
- **What Phase 4 delivers before this part** ([The Plan of a Run](2026-12-21%20The%20Plan%20of%20a%20Run.md)): `TestIdentity.Variant`, the raw `$name` of a test's variant; the variant in the name of a recording set and `RecordingSet.Variant`; `variant` in `results.jsonl`, `recordings.jsonl` and `reviews.jsonl`. All of them are null, or left out, for a test without models.

### What a prototype showed

A prototype of the design was run on 2026-12-21 over the two source folders (225 files, 250 test methods) and over eleven past commits.

| Question | Answer |
|---|---|
| Does everything bind? | Yes. No name was unbound, with the references of the running test process and one tree of global usings |
| How long does the graph take? | 2 to 3 s the first time in a process, about 1.5 s after that (24 cores, one tree per task). Without parallel work 4 to 7 s. Not measured in CI, whose runners have 4 cores |
| How many tests does a changed declaration reach? | Half reach 2 or fewer, about a quarter more than 5, about a tenth more than 17. 230 of the 2,729 reach more than the 25 tests that `-MaxTests` allows. `App.WaitForReadyAsync` reaches 240, and 48 declarations reach all 250 |
| What does a move cost? | `Pages/` with a new namespace, `public` for `internal` and another order of files: 2,128 declarations, 0 changed |

The replay of past commits, tests reached through other code:

| Commit | Today | With the graph | Difference |
|---|---|---|---|
| `7851c583f` | 123 | 3 | 120 too many today |
| `755b3d8f3` | 144 | 239 | 97 missed and 2 too many today |
| `725868724` | 83 | 0 | 83 too many today |
| `42b77a638` | 0 | 3 | 3 missed today |
| `f0a9c236a`, `10cec5fd2` | 3 each | 4 each | 1 missed each |
| `52f073010` | 1 | 0 | 1 too many |
| Four others | 0 | 0 | None |

A closure over simple names, without binding, is no alternative: a tenth of the members then reach more than 242 of the 250 tests.

## Proposed Changes

```mermaid
flowchart LR
    Git["git: changed files since<br/>the merge base"] --> Tests["tests before and after<br/>(name, source hash)"]
    Git --> Decl["declarations before and after<br/>SourceDeclarations"]
    Decl -->|"a declaration changed"| Graph["who reaches it<br/>SourceGraph"]
    Tests --> Selection["ChangedSelection"]
    Graph --> Selection
    Selection --> File["recording-selection.json"]
    Selection --> Fresh["RecordingFreshness"]
    File --> Script["Record-Tests.ps1"]
```

### 1. One list of source folders

`RecordingSelector` gets the folders whose code runs in the admin suite's tests:

```csharp
// The folders whose code runs in the admin UI tests, relative to the repository.
public static readonly IReadOnlyList<string> SourceFolders = [ProjectFolder, "src/Platform/Automation.Shared/src"];
```

- The git diff, the source graph and `RegexOptionsTests` read this list. The field `RegexOptionsTests.Folders` stays and takes its value from `RecordingSelector.SourceFolders`. Phase 6 adds one more folder to the field: the journey suite, whose patterns reach Playwright and which no admin test runs.
- `ProjectFolder` stays, because the tests, the snapshot and the annotations are in that folder.
- A later part that moves code of the admin suite into a new project adds the project's `src` folder here, in the same commit as the move. [Journeys](2026-12-21%20Journeys.md) does so for the page objects. The CLI suite's code stays out, because no admin test runs it, and because it uses `RegexOptions.CultureInvariant`, which `RegexOptionsTests` refuses.
- The selector and the graph leave out `bin/` and `obj/` of a folder, and `Narration/` and `Checks/` of the suite, because no test of a case uses them. `RegexOptionsTests` still reads `Narration/` and `Checks/`, as today.
- A folder that does not exist has no sources. The in-memory tests of the selector need this, and the test over the real sources (section 9) finds a wrong path.

### 2. Changed declarations

A new file `S/Narration/SourceDeclarations.cs` reads C# sources with Roslyn's syntax and no compilation. It replaces `TestNarration.MemberHashes`.

```csharp
public static class SourceDeclarations
{
    // Each declaration of a file: its key and the syntax that belongs to it.
    public static IEnumerable<(string Key, SyntaxNode Part)> Of(SyntaxNode root);

    // The key of the declaration that holds the node; null outside a type.
    public static string? KeyOf(SyntaxNode? node);

    // sha256 of each declaration, by key, over all the sources together.
    public static IReadOnlyDictionary<string, string> Hashes(IEnumerable<string> sources);

    // The keys that are new, removed or different, in ordinal order.
    public static IReadOnlyList<string> Changed(IEnumerable<string> before, IEnumerable<string> after);
}
```

**The key** is `<Type>.<Member>`, and `<Outer>.<Inner>.<Member>` for a nested type. It has no namespace and no file, so a declaration that only moves keeps its key.

| Declaration | Key |
|---|---|
| Method, property, event, each variable of a field | `<Type>.<Member>` |
| Indexer | `<Type>.this[]` |
| Class, struct, record, interface: attributes, type parameters, constraints, primary parameters, base list | `<Type>` |
| Constructor, destructor, operator, conversion | `<Type>`, because a use names the type and not the member |
| Enum with its members, delegate | `<Type>` |
| Member of an `extension(…)` block | `<Type>.<Member>`, without the block |

**The hash** covers the texts of the tokens, so comments and layout do not count. It leaves out `public`, `internal`, `protected` and `private`, because a move into a shared project makes types public and changes nothing that a recording shows. Other modifiers of a type, such as `sealed`, do not count either. Overloads, and the parts of a partial type, have one key. Their parts are hashed in ordinal order, so the order of files and members does not count.

**The text.** In the text of a token, `\r\n` becomes `\n`, here and in `TestNarration.Tokens`. `RecordingSelector.Git` sets `StandardOutputEncoding` to UTF-8. With both, the comparison of every unchanged file with its own commit finds no change. The published hashes stay the same: no test method has a literal over several lines today. Without the rule, the first such test would get one hash on Windows and another on the Linux runner of the check.

**What is compared:** the declarations of all changed files at the merge base with those of all changed files now, as two sets. A file that only moves, or only changes its namespace, gives no change. Two types with the same name in two namespaces share a key; a change of one then counts for both. The sources have no such pair today.

### 3. The source graph

A new file `S/Narration/SourceGraph.cs` finds the tests that reach a declaration. It compiles the sources in memory and follows bound symbols.

```csharp
public sealed class SourceGraph
{
    // sources: path relative to the repository -> text, of SourceFolders.
    public static SourceGraph Build(IReadOnlyDictionary<string, string> sources);

    // "<path>:<line> <name>" of each name that binds to no symbol.
    public IReadOnlyList<string> Unbound { get; }

    // The key and every declaration that reaches it, directly or through others; tests too.
    public IReadOnlySet<string> UsersOf(string key);
}
```

**The compilation.** All sources are one `CSharpCompilation`, plus one constant tree with the global usings that the SDK, TUnit and the project files add. The references are the assemblies of the test process, `AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")`, without `42.Platform.*`, whose sources are in the compilation. This list has everything the suite uses, needs no build evaluation and no restore, and is the same under `dotnet run` and `dotnet test`. When it is missing, `Build` throws `InvalidOperationException` with that reason. Nothing is emitted, so errors of the compilation do not matter. The references are created once per process.

**The edges**, from a declaration to what it uses:

| Edge | Why |
|---|---|
| To the declaration of every symbol that a name, an object creation, an index access (also `?[`) or a constructor call binds to. An ambiguous name goes to all its candidates | The direct use |
| From a member to its own type | A change of the type's header, such as its base class, concerns every member |
| From a base member to each override, and from an interface member to each implementation | A test that calls the declared member runs the other one |
| From a type to its members that override or implement a member declared outside the sources, such as `CleanUpAsync`, `RequiredUser` or a fixture's `SetUpAsync`, and to its hooks (`[Before(…)]`, `[After(…)]`) | The framework calls them, and no source does. The fixtures of Phase 5 need this rule: a test that reads a fixture through a property reaches the property, its type, and so its `SetUpAsync`. The sources have no hook today. Without the rule, the selector would miss the first one and give no sign of it |
| From a name that does not bind to every declaration with that simple name. `nameof` is left out | A gap must select too much, never too little |

Both sides use `SourceDeclarations.KeyOf`, so a changed key and a node of the graph always agree. `UsersOf` walks the edges backwards. All 2,729 walks together take less than 50 ms.

**What the graph does not see:**

- Code that only the session runs, such as `PlatformAutomationSetup`, the sign-in flow and the target check, and a call through reflection. No test reaches them, so they are listed (section 4) and select nothing. A change there is a reason for a full refresh when it changes what a recording shows.
- A member that only the compiler calls, without a name in the source: `Deconstruct`, the `Add` of a collection initializer, a `GetEnumerator` or `GetAwaiter` without an interface, a method behind the query syntax. `Unbound` does not show it. The sources declare no member that is used this way today. The comment at the top of `SourceGraph` lists them.

**Cost.** `Changed` builds the graph only when a declaration other than a test method changed. `NarrationTests`, `All`, `Cases` and `Area` never build it. One test over the real sources does (section 9). It is a test of its own and adds about 3 s to the category `Narration`. A graph over a few sources in memory takes about 0.1 s.

### 4. The selection `Changed`

```csharp
public ChangedSelection Changed(string baseRef);

// The keys that differ between a commit and the working tree; null when git does not know the commit.
public IReadOnlySet<string>? ChangedSince(string commit);

// Unused: changed declarations that no test with a case reaches.
public sealed record ChangedSelection(IReadOnlyList<SelectedTest> Tests, IReadOnlyList<string> Unused);

public sealed record SelectedTest(NarratedTest Test, string Reason)
{
    // The changed declarations the test reaches, in ordinal order.
    public IReadOnlyList<string> Members { get; init; } = [];

    // The test, its class or its model changed, and not only code that it uses.
    public bool Direct { get; init; } = true;
}
```

`SelectedTest` stays inside `RecordingSelector`, and `ChangedSelection` goes next to it. The steps of `Changed`:

1. `git merge-base <baseRef> HEAD`.
2. `git diff --name-only <mergeBase> --no-renames -- <SourceFolders>` and `git ls-files --others --exclude-standard -- <SourceFolders>`. `--no-renames` gives both paths of a renamed file. It keeps the `.cs` files of section 1 and the `.json` files below `Tests/`. Without such a file the selection is empty.
3. It reads the sources twice: as they are now, and as they were. The old state is the working tree with each changed file replaced by `git show <mergeBase>:<path>`, or left out when it did not exist.
4. It parses the tests of both states, with their models, and compares them by name and source hash. It compares over all files, so a test class that moves to another folder is no new test. It leaves out skipped variants in both states. So a variant that loses its `$skip` counts as new and gets its first recording.
5. It takes the changed declarations of the changed `.cs` files (section 2), without the test methods of both states, because step 4 compares those.
6. When a declaration is left, it builds the graph of the current sources and finds the tests of each declaration. The graph knows a method, so all variants of a method are reached together.
7. It gives each test with a case one reason, the first that applies, and sorts by area and name, as today:

| Reason | When | `Direct` |
|---|---|---|
| `new variant` | The test is a variant that the old state does not have, and the old state has its method | Yes |
| `new test` | The old state does not have the test | Yes |
| `test changed` | The `MethodHash` differs (section 5) | Yes |
| `model changed` | Only the `SourceHash` differs: the model or the `$case` changed | Yes |
| `uses <Type>.<Member>, …` | It reaches changed declarations. At most three are named, then `…` | Only when the key of one of them is `<Class>` or starts with `<Class>.`, with the test's own class |

`Members` is filled for every selected test, also for one that changed itself, because the freshness check needs it (section 8). `All`, `Cases` and `Area` give direct tests without members, as today.

**Removed code.** A declaration that is gone has no node in the graph. Its callers had to change, so they are in the diff themselves. It selects nothing by itself, and appears in `Unused`. The one exception is a removed `override` or hook: its callers stay as they are. `Unused` shows it to the author, and no page object overrides a member today. A removed test and a removed variant have nothing to record.

**`Unused`** makes the limit visible: the author sees a change that no test reaches.

`ChangedSince(commit)` first asks `git rev-parse --verify --quiet <commit>^{commit}`. When that fails, the answer is `null`. Then it does steps 2, 3 and 5 against that commit, and keeps the result per commit. `Changed` uses the same code for the merge base.

### 5. Tests with JSON models

The project embeds its models like the CLI suite: `<EmbeddedResource Include="Tests\**\*.json" />`.

**One `NarratedTest` per variant.** `TestNarration.Parse` gets the text of the models beside a file:

```csharp
public static IReadOnlyList<NarratedTest> Parse(
    string relative,
    string source,
    Func<string, string?> normalizeCaseId,
    Func<string, string?>? models = null);   // class name -> the text of <Class>.json in the same folder, or null
```

`Read` takes it from the file system, and the selector from the state it parses. The model file is read by `ScenarioModels.Parse`, the reader that the tests use. A method without a key in the file is one test, as today.

| Member of `NarratedTest` | Value for a variant | Value without models |
|---|---|---|
| `Variant` (`string?`, new) | `$name` | `null` |
| `Skipped` (`bool`, new) | True with a `$skip` | `false` |
| `MethodName` (new) | `<Class>.<Method>` | The same |
| `Name` | `<Class>.<Method>(<$name>)` | `<Class>.<Method>` |
| `Cases` | The `$case` alone, canonical like a `[TestCase]`, else the links of the method and the class | As today |
| `Steps`, `Phone`, `File`, `Line` | Those of the method | As today |
| `MethodHash` (new) | Today's hash, of the C# alone | Equal to `SourceHash` |
| `SourceHash` | See below | As today |

`Identifiers` goes, because the graph replaces it. Code that wants `<Class>.<Method>` now takes `MethodName`: the selection file and the graph's keys.

**The source hash.** The hashed text is today's text, then the line `model <ModelHash>`, then with a `$case` the line `case <canonical id>`. The case counts because the recording shows its steps and expected results. `$labels` and `$skip` do not count. A test without models has no such line, so its hash stays, and the 249 published recordings stay current.

`ScenarioVariant.ModelHash` is defined in section 1.4 of [Input and Output Models of a Test](2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md). Its rules are in section 2.2 of [the corrections](2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md). This part needs it first, so it builds it, in `UI.Automation.Runtime`:

```csharp
// sha256:<hex> of the model's canonical JSON, computed from Model.
public string ModelHash => CanonicalJson.HashOf(Model);   // CanonicalJson: new, internal, in src/Scenarios
```

The canonical JSON has the keys of every object in ordinal order, arrays in their order, no whitespace, numbers as the file writes them, and strings written by one encoder, so `é` and `\u00e9` are equal. A `Utf8JsonWriter` with its default options gives this. The order of the keys and a comment therefore do not make a recording old. This part does not build `$shared` and `$variants`, because no admin test needs them yet. Part 3 builds them in the parser, `Model` becomes the merged model, and the hash and the four tools follow without a change.

**The narration checks** compare the method's steps with the case of each variant, because each variant is a test with a case. This is the mitigation that the plan names for "A variant's own case does not match the narration". A problem that has only a file and a line is reported once.

**The snapshot.** A case of `case-steps.json` names its test. The update writes the test's `Name`, or its `MethodName` when several variants of one method share the case. The check accepts both. The committed file does not change, because no test has models.

**A skipped variant** (`$skip`) stays in the narration checks and in the snapshot. Every selection leaves it out, because it cannot be recorded, and the script fails on a selected test that did not pass.

**A model file that does not parse** stops the tool with the message of `ScenarioModelException`, which has every problem of the file. In the old state such a file counts as absent, so its variants are new.

### 6. The selection file

`RecordingSelection` and its entry get optional members at the end:

```csharp
public sealed record RecordingSelection(
    string? Base,
    IReadOnlyList<Entry> Tests,
    IReadOnlyList<string>? Unused = null);

public sealed record Entry(
    /* as today */
    string? Variant = null,
    bool Shared = false);
```

```json
{
  "base": "origin/main",
  "tests": [
    {
      "test": "SampleTests.Restore",
      "cases": ["12"],
      "area": "Annotations",
      "sourceHash": "sha256:…",
      "phone": false,
      "reason": "uses App.WaitForReadyAsync",
      "source": "src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/SampleTests.cs",
      "line": 21,
      "variant": "type",
      "shared": true
    }
  ],
  "unused": ["PlatformTargetCheck.RunAsync"]
}
```

- `test` stays `<Class>.<Method>`, and `variant` is beside it, so an older file reads as before. A `null` is written as `null`, like `base` today.
- `shared` is true for a test that only uses changed code (`Direct` is false).
- `Find` takes an entry whose test and layout match and whose `variant` is null or the test's `TestIdentity.Variant`. An entry without a variant still selects every variant of the method.
- `recording-needs.json` does not change. It holds the case system, the publishers and the store, and no tests.

### 7. `Record-Tests.ps1`

- **It says what it found.** Above the list, for the selection `Changed`: `12 test(s) to record: 3 changed, 9 use changed code.` A line of the list names the variant: `SampleTests.Restore(type) (case 12): …`. Below the list, when there are any: `Changed, but no recorded test uses: <keys>`, at most 20 keys and then the number of the others. These keys are also printed when there is no test to record.
- **The stop** keeps `-MaxTests` 25 and gives both numbers: `120 tests are more than -MaxTests 25: 3 changed, 117 use changed code. Record the 3 with -DirectOnly, all of them with -Force, or others with -Selection Cases or Area.` The part about `-DirectOnly` is there only when it helps: both groups have tests, and the changed ones are at most `-MaxTests`. For the other selections the message stays as it is.
- **`-DirectOnly`** (new switch) leaves out the tests that only use changed code. Before the count, it removes the entries with `shared` from `recording-selection.json`, so `Recording:Tests` has the same list. It writes the file with `ConvertTo-Json -Depth 5`, because the default depth turns `cases` into a string. When no entry is left, it says how many tests were left out and ends with 0.
- **After the merge.** Below the report's table one line says how many tests `-DirectOnly` left out, and how to record them after the merge: the pipeline `Platform.UI.Admin.Recordings` with `selection` `changed` and `base` the commit of `main` before the merge. The pipeline has both inputs and already passes `-Force`.
- **The results** are matched by class, method and variant: the last part of `className`, `methodName` and `variant` of `results.jsonl`. The published sets and the reviews are matched by `test`, `variant` and `case`. Phase 4 writes the `variant` of all three files and leaves it out for a test without one. PowerShell reads a missing member and a `null` as equal.
- **The table** has one row per test, variant and case. The first cell is `<Class>.<Method>` or `<Class>.<Method>(<variant>)`. A test is on one layout, so the layout needs no column.
- The help text at the top names shared code and `-DirectOnly`.

### 8. The freshness check

```csharp
public static Task<string?> CheckAsync(
    ITestRecordingSource recordings,
    string caseId,
    RecordingSelector.SelectedTest selected,
    Func<string, IReadOnlySet<string>?> changedSince,
    CancellationToken cancellationToken = default);
```

`WarningsAsync` gets `changedSince` too, and `RecordingFreshnessCheck` passes `RecordingSelector.ChangedSince`. The check of one case, in this order:

1. The newest complete set with a timeline whose `Variant` is the test's. None: `Testiny case 12 has no complete recording yet.`, and for a variant `… no complete recording of the variant type yet.`
2. Its `sourceHash` against the test's, with today's message. For a test without members this is the whole check, as today.
3. For a test with `Members`: the declarations that changed since the set's commit.

| The commit of the set | Answer |
|---|---|
| None of the test's `Members` differs between it and the working tree | Current |
| Some differ | `The newest recording of Testiny case 12 (<timeline file>) is older than the change of App.WaitForReadyAsync.`, with at most three names |
| Git does not know it | `The newest recording of Testiny case 12 (<timeline file>) is of commit 1a2b3c4, which is not in this repository, so it may show older code.` |

The check compares contents and not the order of commits. A recording made on the branch after the last change of the shared code is current, and so is one made before a change that was taken back. A set's name has 7 characters of the commit. An ambiguous one counts as unknown.

An unknown commit is common: it is the commit of every recording that an earlier pull request made, because the merge rebases (Current State). Such a recording cannot show a change that this pull request makes, so the warning is right. One case gets a warning that it does not need: a branch that was recorded and then rebased. A new recording fixes it.

**The warnings.** A direct test keeps its annotation per case. All tests that only use changed code share one annotation without a file: `::warning title=Recordings of tests that use changed code::9 tests use changed code (App.WaitForReadyAsync, …), and their newest recordings do not show it: <up to 10 names>, and … more. Record them: <command>`. One change of `App` would otherwise give 240 lines. The title has no colon, because the workflow's summary cuts each line at the first `::` with a pattern that allows none before it.

A change that 250 tests reach makes 250 lists and up to 250 downloads in Testiny, one after the other. We estimate a few minutes and did not measure it. The job has 20. The check is a warning and never fails, as today.

**The workflow** `Platform.UI.Admin.Recordings-check.yml` runs for every folder that the selector reads:

```yaml
paths:
  - 'src/Platform/UI.Admin.AutomationTests/src/**'
  - '!src/Platform/UI.Admin.AutomationTests/src/Checks/**'
  - '!src/Platform/UI.Admin.AutomationTests/src/Narration/**'
  - 'src/Platform/Automation.Shared/src/**'
```

A test compares these paths with `SourceFolders` (section 9). So `Platform.UI.Admin.AutomationTests-checks.yml` gets `.github/workflows/Platform.UI.Admin.Recordings-check.yml` in both of its path lists. Otherwise a change of the workflow alone would not run the test.

### 9. The checks of the sources

**The guard goes.** `S/Checks/ScenarioModelsTests.cs` is rewritten around a new `S/Checks/ScenarioModelsCheck.cs`, in the category `Checks`:

```csharp
public static class ScenarioModelsCheck
{
    // Every model file embedded in the assembly.
    public static IReadOnlyList<string> Problems(Assembly assembly);

    // One file against its test class.
    public static IReadOnlyList<string> Problems(Type testClass, ScenarioModelFile models);
}
```

It reports:

- an embedded `.json` that is no class of the assembly, so no test would read it;
- every problem of a file that does not parse;
- a key that is no public method with `[Test]` and `[MethodDataSource]`;
- a test method whose data source returns `TestDataRow<…>` and throws. `JsonModels.Read` throws when the file or the method's key is missing. The check calls these data sources, because no other check finds the mistake: TUnit gives such a test no category, so a run with a category filter leaves it out, and the four tools read the method as a test without variants;
- a method that does not take its model as its only parameter;
- a variant that does not bind to that parameter's record (`ScenarioVariant.Bind`);
- a label that is a constant of `PlatformCategories`. The suite acts on these categories, and the source gives them to the whole method: a variant with the label `PhoneOnly` would be selected for the desktop, skipped there, and never recorded. The CLI suite has the same rule.

**No admin test becomes data-driven here.** The in-memory tests below cover every rule. A converted test would only add a fixture that also needs a new recording, a new entry in the snapshot and a family of cases that differ in their data only. The suite's most similar pair differs in the role.

**Tests of the tools.** All are plain tests on sources in memory, with git answered by the test, as today, unless noted. All have the category `Narration` or `Checks`, because the workflow selects by it. `TestNarrationTests` gets the category it lacks.

| Test class | What it adds |
|---|---|
| `SourceDeclarationsTests` (new) | The keys of the table in section 2; each variable of a field; an escaped name; a moved file, a new namespace, another access modifier, another order and another line end in a literal give no change; a changed overload, base list and enum member give one. It takes over the two tests of `MemberHashes` |
| `SourceGraphTests` (new) | Two pages with an `OpenAsync` each; a step reached through the base class, a step class and an interface; a fixture on the class and one read through a property; a data source named with `nameof`; a model record and its enum; a constructor; an extension member; a hook of a base class; a name that does not bind |
| `SourceGraphTests`, over the real sources, skipped outside the repository | `Unbound` is empty, and its message says which line to fix or which global using to add. Every folder of `SourceFolders` exists and has sources. `AuthKitHostedPage.EnterCredentialsAsync` of `Automation.Shared` reaches `SignInTests.SignIn_SignedOutDeepLink_ReturnsToThePage`. The workflow of section 8 has a path for every folder |
| `RecordingSelectorTests` | A changed shared step selects its tests, with `Direct` false; a helper and a header of a test class; a file that moves to another source folder selects nothing; `Unused`; a removed declaration; a model that is added, edited, reordered or removed; a changed `$case`; a skipped variant, and one that loses its `$skip`; `ChangedSince` with an unknown commit. The pinned reason `uses FilterCount` becomes `uses SamplePage.FilterCount` |
| `RecordingFreshnessTests` | A set of another variant; a set before and after the change of a member; an unknown commit; one annotation for the tests that only use changed code |
| `TestNarrationTests`, `NarrationChecksTests` | Variants with and without `$case`; the narration against each variant's case; the snapshot with `Name` and `MethodName`; the hash with a model. A literal pins the hash of a test without models |
| `ScenarioModelsTests` | Each rule of the check on models in memory. The fixture is a test method of the class itself, whose data source returns one row written in code. And the check over the assembly, which has no model file yet |
| `UI.Automation.Runtime/test/Scenarios/ScenarioVariantHashTests` (new) | `ModelHash`: key order, whitespace, comments and escapes do not count; a value and the order of an array do |
| `UI.Automation.Runtime/test/Recording/RecordingSelectionTests` | `Find` with and without a variant; a file without the new members; the round trip |

### 10. Docs

| File | Change |
|---|---|
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | Line 286: a family of cases may be variants from JSON models, with the rules of section 9. Lines 301 to 305: what `Changed` takes, `-DirectOnly`, the unused declarations. The routine below them: "a page object" becomes "a page object or shared code". Line 331: the freshness rule. Lines 362 to 364: one narration for the cases of all variants, and the snapshot's names |
| `docs/Libraries/Testing/UI.Automation/guide/09-recordings.md` | Lines 62 to 64: the narration checks take each variant as a test. Lines 356 to 360: the selector, the script and the freshness check. Line 364: the excerpt of `RecordingFreshness.CheckAsync`. Line 402 and the lines around it: the messages |
| `…/guide/10-scenario-models.md` | Lines 197 and 222: the admin suite takes variants; the messages of the new check instead of the guard's |
| `…/guide/12-step-libraries-and-shared-fixtures.md` | Line 61: a change of a shared step selects its tests. The excerpt shows `RecordingSelector.SourceFolders` instead of `ProjectFolder`. Phase 5 finishes the chapter |
| `…/guide/14-validating-changes.md` | Lines 82 and 103: shared code next to page objects, and the message about an older recording |
| `…/guide/16-troubleshooting.md` | Line 198: the row of the guard goes; rows for the messages of `ScenarioModelsCheck`, for an unbound name, and for a recording older than a shared change |
| `docs/Libraries/Testing/UI.Automation/readme.md` | The `Tests` row of the recording settings (line 132) and the limit (line 858): an entry may name a variant. `ScenarioVariant` (line 598): `ModelHash` |
| `docs/Libraries/Testing/UI.Automation/tholistic-plan.md` | Line 86, and the risks in lines 193 to 195: what holds now |
| `docs/Libraries/Testing/UI.Automation/tholistic.md` | Line 96: the item of Phase 1 is done, with a link to this spec's review |
| `src/Platform/Automation.Shared/README.md` | A change here selects the recordings of the admin tests that reach it, so the routine of a pull request applies |
| `docs/github/workflows.md` | Lines 18 and 28: the checks and the paths |
| `CLAUDE.md` | The rows of the two workflows, and the routine in the row of `UI.Admin.AutomationTests/` |
| The comments in both workflow files and at the top of the changed classes | What they do now |

### 11. Errors

| Situation | What happens |
|---|---|
| Git fails (no merge base, no repository) | `InvalidOperationException` with git's message, as today. The script stops, and the check's job shows it without failing the pull request |
| A name does not bind | The selection takes every declaration of that name, and the test over the real sources fails in the pull request |
| A source has a syntax error | The suite does not build, so the tools do not run |
| A model file does not parse | The tools and the check stop with the reader's message |
| Testiny does not answer | As today |

### Done when

- The category `Narration` and the category `Checks` pass, also after the guard is gone, and so do the unit tests of `UI.Automation.Runtime`.
- `RecordingSelectionUpdate` with the selection `All`, run before and after this part, gives the same 249 source hashes.
- On Windows, `Changed` after an edit of one comment in a page object with a literal over several lines, such as `App.SET.cs`, selects nothing.
- A temporary change in `Automation.Shared` selects the tests that reach it, with `shared` set. A temporary move of a page object selects none.
- One admin test takes a model file for a trial: it passes the checks, is selected as `new variant` per variant, and is taken back again. (`model changed` needs the file in the merge base, so the in-memory tests prove it.)
- `Record-Tests.ps1 -Preview` runs with a selection that has both groups, and once with `-DirectOnly`.
- `Invoke-ScriptAnalyzer` on the script and `actionlint` on the workflows report nothing new.
- The review in `specs/reviews/` has the numbers of these runs.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-18 | Variants and cases | A variant reports to its own `$case`, or else to the method's `[TestCase]`, never to both |
| 2026-12-19 | The admin suite | A check refuses JSON models until the four tools read them. Then the check goes |
| 2026-12-19 | Shared code | When step libraries or page objects move into a shared project, the selector compares that project too |
| 2026-12-20 | The hash of a model | `ScenarioVariant.ModelHash`, over canonical JSON |
| 2026-12-21 | The order of the work | After the plan of a run, which gives the variant its name, and before any code moves |

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| A graph of bound symbols | It is the only rule tried that follows a call through a helper and does not take most of the suite. It costs 2 to 3 s, only when shared code changed | Simple names, as today: 861 declarations select nothing although tests reach them. A closure over simple names: a tenth of the members select almost every test |
| References from the running test process | No build evaluation, no package paths, and always the versions the suite runs with | `MSBuildWorkspace`: more packages, a restore, and a slower start |
| A name that does not bind counts as every member of that name | A gap must not hide a test | An error that stops the selection |
| Everything the framework calls belongs to its type | One rule covers `CleanUpAsync`, the fixtures of Phase 5, and `PlatformTest.RequiredUser` and `GetSkipReason`. A change of the last two selects all 250 tests, which `-DirectOnly` handles | A list of framework members that select nothing: shorter selections, and a list to maintain |
| Access modifiers are not part of a declaration's hash | A move into a shared project makes types public | Every moved type counts as changed |
| `-MaxTests` stays 25, and `-DirectOnly` is new | The author records what the pull request is about. For the rest the author sees the number and decides, and the pipeline can record it after the merge | A higher limit: 240 recordings by accident |
| The published hash does not cover shared code | The 249 published recordings stay current, and a hash of all reached code would change with almost every pull request | A second hash of the reached declarations in `timeline.json`: exact without git, but no published recording has it |
| Freshness compares contents at the recording's commit | It needs no order of commits, and it accepts a change that was taken back | `git merge-base --is-ancestor`: it also needs the commit in the repository, and it says nothing about the contents |
| One warning for all tests that only use changed code | Hundreds of annotations hide the ones on the changed tests | One annotation per test |
| `$skip` leaves a variant out of the selection | Nothing can be recorded, and the full refresh would fail each time | The script accepts a skipped test |
| A label of a variant cannot be a category of the suite | The tools read `[PhoneOnly]` and the others from the method | The tools read the labels too |
| A removed declaration is listed and selects nothing | The code that used it changed, and is selected for that. A removed `override` or hook is the exception (section 4) | The graph of the old sources too: twice the time |

## Later

- The first data-driven test of the admin suite, when a family of cases differs in its data only.
- Changes of `testsettings*.json` and of the project files. They can change what a recording shows, and the tools do not see them. The pipeline's full refresh covers them, as it covers a change of the UI.
- Output models (part 3) can be matched to a recording by the same rule for variants.
