# 14 Validating changes with tHolistic

## What you will learn

Why the Platform's tests are holistic: each part of them proves something about a change that the unit tests cannot. How to read the output diff of a pull request. What a person or an agent that changes code runs before a push, with what each run needs. What to read when a check fails, and in which order.

## Cases as the contract

**The problem.** A change can pass every unit test and still break what a user does. The product is right only if the steps of its cases still hold, and a test that drifts away from its case proves something nobody asked for.

**The concept.** A case is the contract of a behaviour: its steps and expected results, kept in a test management system, Testiny or the case files of repository mode ([07 Cases and test management](07-cases-and-test-management.md#systems-and-providers)). A test links its case with `[TestCase(id)]`. Each suite's catalogue lists every case with its test, and the CLI suite's [catalogue check](07-cases-and-test-management.md#the-catalogue-check) fails a case without a test. So a change of behaviour changes a case first, then its test, then the code. A change that keeps the behaviour keeps the cases and their tests, and they pass.

**Example.** The CLI suite's catalogue check of the gap: every row of `test-cases.md` needs its test, and the message lists each missing method with the attributes it needs. A test that automates a case is in [07, Case links](07-cases-and-test-management.md#case-links).

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Coverage/CatalogueTests.cs#CatalogueTests.EveryCase_IsAutomated -->
```csharp
[Test]
public async Task EveryCase_IsAutomated()
{
    var loaded = Current();
    var missing = loaded.Catalogue.Cases.Where(row => loaded.Find(row) is null).ToList();

    if (missing.Count > 0)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"{missing.Count} of {loaded.Catalogue.Cases.Count} cases of {Catalogue.RelativePath} have no test yet ({loaded.Catalogue.Cases.Count - missing.Count} automated). Each needs the method in the class below, with these attributes and [Covers] that match the Covers column, and a variant row its variant in the class's JSON models (see docs/Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check):");
        foreach (var group in missing.GroupBy(row => $"{row.Section.Folder}/{row.ClassName}"))
        {
            builder.AppendLine($"{group.Key}.cs ({group.First().Section.Name} / {string.Join(", ", group.Select(row => row.SubFolder).Distinct(StringComparer.Ordinal))})");
            foreach (var row in group)
            {
                var variant = row.Variant is null ? string.Empty : $"; in {row.ClassName}.json under \"{row.Method}\": {{ \"$name\": \"{row.Variant}\", \"$case\": {row.CaseIdLiteral}, … }}";
                builder.AppendLine($"  {row.Reference} {row.Name}: {string.Join(' ', ExpectedAttributes(row))}; Covers {string.Join(", ", row.Covers)}{variant}");
            }
        }

        Assert.Fail(builder.ToString());
    }

    await Assert.That(missing.Count).IsEqualTo(0);
}
```

**What goes wrong.**

- A case that no test automates. The catalogue check lists it with the method it needs: `… of … cases of … have no test yet (… automated). Each needs the method in the class below, …`.
- A new option of `sform` that no test covers. The command coverage check fails: `… of … items of sform's command tree are covered by no [Covers] of the tests (… [Covers] read): ….`

**Reference.** [Test management](../readme.md#test-management) in the reference; [The catalogue check](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check) and [Command coverage](../../../../Platform/Cli.AutomationTests/automation-tests.md#command-coverage) of the CLI suite.

## Narration links a case to its test

**The problem.** `[TestCase]` says which case a test is for. It does not say that the test does the case's steps: a test can link its case and check something else.

**The concept.** The narration binds each part of a test to a step of its case: `Step(n, "…")` per step, in the case's order. The admin suite's narration checks compare the numbers with the steps of the case, the recording turns the narration into chapters and captions, and the QA review judges each step by it ([09 Recordings](09-recordings.md#narration-and-its-checks)). So a reviewer of a change can see, per step of the case, the code that does it.

**Example.** The admin suite's check that every test of a narrated area of `Tests/` is narrated:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/NarrationTests.cs#NarrationTests.TheTestsOfANarratedArea_AreNarrated -->
```csharp
[Test]
public async Task TheTestsOfANarratedArea_AreNarrated()
{
    var loaded = Current();
    var problems = NarrationChecks.NarratedAreas(loaded.Tests, NarratedAreas);

    await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
}
```

**What goes wrong.**

- A new test in a narrated area without narration: `… (Tests/…:…): Tests/… is narrated, so its case … needs Step(n, "…") per step.`
- A test that links a case the snapshot of the cases does not have: `…: case … is not in case-steps.json; update the snapshot.` The update reads the cases from Testiny, so it needs Testiny's key ([16 Troubleshooting](16-troubleshooting.md#the-checks-of-the-sources)).

**Reference.** [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test) in the admin suite, and [Steps](../readme.md#steps) in the reference.

## Recordings and reviews as evidence

**The problem.** A green run in CI says that the assertions held. A reviewer of the change cannot see what the test did, and cannot tell a test that checks each expected result from one that clicks through the screens.

**The concept.** A recording of a test that passed is its evidence: a video with the case's steps as chapters, or a terminal recording of the runs of `sform`. Its QA review judges each step of the case, `covered`, `partial`, `uncovered`, `not-narrated` or `no-expectation`, with the evidence and the gaps ([09, The QA review with Claude](09-recordings.md#the-qa-review-with-claude)). Both are published to the case. A pull request that adds or changes a test, or a page object or shared code that tests use (`Automation.Shared`), records the tests it changed and those that reach the changed code, and puts the script's table, with its reviews and gaps, in its description ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)). The freshness check tells when the newest recording of a case is of an older version of its test, or older than a change of the code the test reaches.

**Example.** What `review.json` holds for each step of the case. The verdict comes with the verifications that back it and with what nothing checks:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Recording/Review/CaseStepReview.cs#CaseStepReview -->
```csharp
public sealed record CaseStepReview(
    int Number,
    string Action,
    string? Expected,
    bool Narrated,
    int Verifications,
    int FailedVerifications,
    string Verdict,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> Gaps,
    IReadOnlyList<string> Checks);
```

**What goes wrong.**

- A pull request whose recordings are older than its tests. `Platform.UI.Admin.Recordings-check` warns on it with `The newest recording of Testiny case … (…) is of an older version of the test.` Record the changed tests again: `pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1`.
- A pull request whose recordings are older than the code its tests reach, such as a page object or a step of `Automation.Shared`. The check warns on a test that changed, such as through a helper of its class, with `… is older than the change of <declarations>.`, and gives the tests that only use changed code one shared warning, `<n> tests use changed code (…), and their newest recordings do not show it: …`. Record them with the script, or with `-DirectOnly` only the tests that changed, and the rest after the merge with the pipeline `Platform.UI.Admin.Recordings` (selection `changed`).
- A recording without Claude's verdict. Without a key, the reviews hold the checks of each step only, and the run says so: `The QA reviews of the recordings have the checks only. No reviewer: …`.

**Reference.** [Recording mode](../readme.md#recording-mode) in the reference, and [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) in the admin suite.

## Reading the output diff of a pull request

**The problem.** A recording shows that a test still passes. It does not show whether the product now answers otherwise: a grid with another row, a message with other words, a page with a new control. A test checks what its case expects, and a change elsewhere on the page or in the output goes through unseen.

**The concept.** The table of `Record-Tests.ps1` in the description has a column **Output**, each test's output against its base, and below the table the section **Changes of the output**, one fold per changed test with each change as a `diff` block ([09, The output diff](09-recordings.md#the-output-diff)). The text of the Output column links to the comparison of the two recordings in the player: start its helper (`npm run player` in `docs/42for.net`), open the link, and go from change to change with `J` ([09, The player and its helper](09-recordings.md#the-player-and-its-helper)). There you also see what the output does not say: a changed action or check, a changed expected result, and a picture that differs although the texts are the same. Read each change against what the pull request means to do:

- **Meant.** A change the pull request intends, such as a new column or a new message. Say so in the description, so the reviewer reads it as intended.
- **Not meant.** A change nobody intended is a bug that the test's checks did not catch, or a check that is missing. Fix the code, or add the check to the test.
- **Noise.** A value that changes in every run: a timer, a date computed from today, the order of a list without a sort. The diff leaves out what it knows of that kind: generated names, also in another order, random ids and toasts. Remove any other value at its source: name a generated value with `Placeholders.Set`, add a pattern to the suite's `Output:Normalize`, or sort the list in the product. Noise left in place hides the next real change.
- **`new`.** No base yet: a new test, a new variant, or a test whose recordings are from before the input and output models.
- **`not compared`.** The base could not be read, mostly without the case system's key. Run the script again with the key.
- **`(see note)`.** A doubt about the answer, also about `same`; the notes are below the table. With `the newer set … was passed over`, the base may be older than it should be, so a change may be of another pull request that is already merged ([09, The output diff](09-recordings.md#the-output-diff)).

A changed output never fails a run. The reviewer decides, and the checks in the code decide whether a test passes (decision 12 of [the plan](../tholistic-plan.md#decisions)). For a failed test, there is no diff: a test that did not pass has no published set to compare.

**Example.** The admin suite's measurement found noise of this kind: in two runs of one commit, 13 observations had the timer of a toast at another percentage. The `recording` profile now leaves the timer out of every snapshot:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.recording.json#$.Output.Normalize[2] -->
```json
{ "Pattern": "(?<=- button \"Close\")\\r?\\n *- progressbar \"\\d{1,3}%\"", "Replacement": "" }
```

Its other patterns are for the dates, the times and the random ids of what a test makes, each as narrow as it can be, so that a real change beside the value still shows ([What the outputs leave out](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test)).

**What goes wrong.**

- The comparison fails. The table has no output, and the script warns `The outputs were not compared: <reason>`, which its report has too. The recordings are published all the same.
- One change in many steps. It is told once, at its first step, `also in steps 3 to 7`. A line `Not counted: 2 in toasts, 1 only in another order.` below the changes says what was left out; the player shows it.
- Many tests change at once, each only where the head has a name such as `<time>`. The suite got a new pattern after the bases were recorded, and a published output keeps the text of the patterns it was written with. It happens once per case: the next recording has a base with the same patterns.
- Every test is `not compared`. The script found no key of the case system in the user secrets or in `UITESTS_Reporting__Testiny__ApiKey`.
- A test is `new` with the note `the case has recordings, but none is a base for this run`. Its sets are from before the models, of another variant or layout, or of this branch only.
- A long diff. `output-diff.md` keeps under 40,000 characters, 20 changes per test and 40 lines per change; the tests that do not fit are one line each with their count of changes.

**Reference.** [The output diff](../readme.md#the-output-diff) in the reference, and [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) in the admin suite.

## Stable ids and seeds

**The problem.** To compare a failure on a branch with a pass on `main`, the two runs must name the same test the same way, and must be able to give it the same data.

**The concept.** A test's id is built from its assembly, class, method and display name, `<assembly>/<class>/<method>[/<display name>]`, the same on every machine and in every run. This section is its home. The reports, the artifact folders and the recordings are keyed by it. The data of an attempt comes from the session seed, the test's id and the attempt ([05 Test data](05-test-data.md#seededdata-and-the-runs-seed)). The seed is printed at the start of a run and kept in its properties, and `Execution:Seed` repeats it, so a failure that depends on its data can be run again with the same data.

**Example.** How the TUnit adapter builds a test's id. A variant of JSON models gets its display name from its `$name`, so its id does not depend on the order of the variants ([10 Scenario models](10-scenario-models.md#a-variants-identity-and-case)):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/TestIdentityFactory.cs#TestIdentityFactory.CreateId -->
```csharp
public static string CreateId(string assembly, string className, string methodName, string? displayName, string? instanceId = null)
{
    var id = $"{assembly}/{className}/{methodName}";
    if (!string.IsNullOrEmpty(displayName) && !string.Equals(displayName, methodName, StringComparison.Ordinal))
    {
        id = $"{id}/{displayName}";
    }

    return string.IsNullOrEmpty(instanceId) ? id : $"{id}#{StableHash.Fnv1a32(instanceId):x8}";
}
```

The runtime's own test that pins the hash of a seed and a test's id. `string.GetHashCode` differs per process, so the data of an attempt could not be repeated with it:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/test/Data/SeededDataTests.cs#SeededDataTests.Combine_IsPinned_SoASeedReproducesInEveryProcess -->
```csharp
[Fact]
public void Combine_IsPinned_SoASeedReproducesInEveryProcess()
{
    // string.GetHashCode is randomized per process; this value must never change between runs or machines.
    StableHash.Combine(42, TestId, 1).ShouldBe(StableHash.Combine(42, TestId, 1));
    StableHash.Combine(42, TestId, 1).ShouldBe(PinnedSeed);
    StableHash.Combine(42, TestId, 1).ShouldBeGreaterThanOrEqualTo(0);
}
```

**What goes wrong.**

- A failure that does not come back on a second run. The second run had another seed. Take the seed from the first run's start line, `UI automation run … '…': seed … (Execution:Seed repeats the data), …`, and run with `--test-parameter Execution:Seed=<seed>`.
- A test that renames its method or class. Its id changes, so its history of reports and recordings starts again. A variant of the JSON models keeps its id as long as its `$name` stays ([10 Scenario models](10-scenario-models.md#a-variants-identity-and-case)). The plans of the two commits show a rename as one `- <id>` and one `+ <id>` ([11, Comparing two runs](11-the-plan-of-a-run.md#comparing-two-runs)).

**Reference.** [Execution](../readme.md#execution) and [A variant's identity and cases](../readme.md#a-variants-identity-and-cases) in the reference.

## What an agent runs

**The problem.** An agent that changes code has no deployed target, no secrets and limited time. It needs to know which checks prove its change, and which of them it can run where it is.

**The concept.** The checks without a target run anywhere and are the minimum for every change. The tests of the cases need a target: the mock build of the admin UI needs no secret, the local platform needs the pool passwords in the user secrets. Pick by what the change touches:

| The change touches | Run | Needs |
|---|---|---|
| A test or a check of the admin suite, or `UI.Admin.Automation`: a page object, the data, the sign-in or the target check | `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"`, then for `UI.Admin.Automation` the journeys' checks, `dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"`: the journeys use it too; for `OneTimeSecretDialog` or a page object that opens it, for `FeatureLimits` or a page object that uses it (such as `ProjectSettingsPage` and `MachineCreateDialog`), for `OrganizationsPage`, for `App` (`ExpectNoToastAsync` and `ExpectQueryAsync`) and for `InvitationLandingPage` also `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=ChromiumChecks]"` | Nothing; Playwright's Chromium for the category `ChromiumChecks`, which is skipped without it (and fails without it when `CI` is `true`) |
| `Automation.Shared`: a step class, the AuthKit steps, the roles or the target settings | `dotnet test --project src/Platform/Automation.Shared/test`, then the admin suite's checks, `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"`, then the CLI suite's self tests, `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"`, then the journeys' checks, `dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"`: the three suites use it | Nothing; Playwright's Chromium for the self tests of the device page, which are skipped without it |
| `sform`, `Cli.Automation` (the runner of `sform`, the homes, the sign-ins), a test of the CLI suite, or a case file | `dotnet test --project src/Platform/Cli/test`, then `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"`, then for `sform` and `Cli.Automation` the journeys' checks, `dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"`, then the guide's checks, `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"` | Nothing; Playwright's Chromium for the self tests of the device page, which are skipped without it |
| A journey, a case file of the journeys, or the journey suite's code | `dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"`, then the admin suite's narration checks, `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"`: `JourneyNarrationTests` holds each journey to its case file, and `StepClassTests` and `RegexOptionsTests` read the journeys' code | Nothing |
| A package of the platform | `dotnet test --project src/Libraries/Testing/UI.Automation.<Package>/test`, for `Runtime.TUnit` also `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/testint` (the base class of the shared fixtures, and the secrets of a failure, in TUnit's own engine), then the guide's checks, `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"` | Nothing |
| This guide, or a page that it links | The guide's checks, `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"`: `GuideExcerptTests` and `GuideLinkTests` | Nothing |
| A move or a rename of tests, or of their classes, categories, cases or variants | A run of the suite in a worktree of `main`, then a run on the branch with `UITESTS_Execution__ComparePlan=<the plan of main>`, both with `dotnet run` ([11, Comparing two runs](11-the-plan-of-a-run.md#comparing-two-runs)); the log lists every test that the branch adds, removes or changes | Nothing; a worktree of `main` |
| The admin UI, or what its tests check | `UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"` | The mock build on `http://localhost:5174` (`npm run dev:mock`) and Playwright's browsers; no secret |
| The API or `sform` end to end | `UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"` | The local platform from the Aspire host and the CLI pool's passwords |
| A seam between the admin UI, `sform` and the API | `UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Journey]"` | The local platform from the Aspire host and the admin pool's passwords; no run of the admin suite at the same time ([13, Limits on sessions](13-journeys.md#limits-on-sessions)) |

The guide quotes the code of the three suites, of their shared projects and of the packages, so a rename there can break one of its examples: the guide's checks belong to every row but the last three.

A pull request that adds or changes a test of the admin suite, or a page object or shared code that its tests use, also follows the routine of the root `CLAUDE.md`: narrate the test, push, run `Record-Tests.ps1` after the last change to the tests, and put its table in the description. The script records the admin suite only. The recordings of the CLI suite need its target, so the workflow `Platform.Cli.Recordings.yml` makes them, run by hand ([Record a test](../../../../Platform/Cli.AutomationTests/automation-tests.md#record-a-test)).

**Example.** CI runs the same target-free checks of the admin suite, the guide's among them, on every pull request that touches one of the three suites, their shared projects (`Automation.Shared`, `UI.Admin.Automation`, `Cli.Automation`), the platform's packages, the guide or the pages it links, in `Platform.UI.Admin.AutomationTests-checks.yml`:

```yaml
- name: Checks and narration checks
  run: dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"
```

Two more jobs of that workflow run the unit and integration tests of the packages and of `Automation.Shared`, and the tests of the script that masks the results of the three automation workflows. `Platform.Cli.UnitTests.yml` does the same for the CLI: its unit tests, then the categories `SelfTest` and `Coverage` of the CLI suite. `Platform.Journeys.AutomationTests-checks.yml` builds the journeys, and so `sform`, and runs their category `Checks`.

**What goes wrong.**

- A green run that ran nothing. Without a target, every test of a case is skipped with `UITESTS_Target__BaseUrl is not configured; see ….` and the run exits `0`. A skipped test proves nothing about its case.
- A filter that matches nothing, such as `Category=Access` for the category `Area-Access`: the run exits `8` ([16, Exit codes](16-troubleshooting.md#exit-codes)).
- TUnit's filter given to the whole solution: `dotnet test --solution 42.mono.slnx --treenode-filter …` exits `5`, because the xUnit modules refuse the option. Give it with `--project`.

**Reference.** [Running](../readme.md#running) and [Attributes and filters](../readme.md#attributes-and-filters) in the reference; the workflows in [docs/github/workflows.md](../../../../github/workflows.md).

## What to read when a check fails

**The problem.** A failed run prints many lines. A reader who sees only "failed" fixes the wrong thing, or changes the check until it passes.

**The concept.** Every check of the platform says what is wrong, where, and what fixes it. Read in this order:

1. The check's message. A check of the sources names the file and the line (`Tests/<file>:<line>`) and the fix. A test of a case names the step it failed in.
2. The test's folder in the run directory, for a failed attempt `input.json` first: what the attempt was given, the variant's model, the value of each placeholder, the seeds, the profile and the target, so the failure can be repeated with its data. Then `output.json`, what the product answered up to the failing step, and `failure.png`, `trace.zip`, `console.log` and the CLI suite's `sform-<n>.txt` with each run of `sform`. A retried test has a folder per attempt (`attempt-2/`), each with its own seed.
3. `results.jsonl`, for the run as a whole: the run with its properties (profile, target, browser, seed, commit) and its planned tests, then every result.
4. `plan.json`, next to it, for a test that is missing from the results: every test the run selected, with its cases, the skips of its attributes and its constraints. A run without a target, or one whose target check failed, has this file only.

Fix the code, the test or the case. Never change a check, a snapshot or a catalogue only to make it pass: they are the contract that the change is checked against.

**Example.** The narration check builds one line per problem, with the test, its file and line, and the fix:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/NarrationChecks.cs#NarrationChecks.NarratedAreas -->
```csharp
public static IReadOnlyList<string> NarratedAreas(IReadOnlyList<NarratedTest> tests, IReadOnlySet<string> areas)
{
    ArgumentNullException.ThrowIfNull(tests);
    ArgumentNullException.ThrowIfNull(areas);

    return tests
        .Where(test => areas.Contains(test.Area) && !test.IsNarrated)
        .Select(test => test.Cases.Count == 0
            ? $"{Where(test)}: Tests/{test.Area} is narrated, so the test links its case with [TestCase(id)] and narrates it with Step(n, \"…\") per step."
            : $"{Where(test)}: Tests/{test.Area} is narrated, so its case {string.Join(", ", test.Cases)} needs Step(n, \"…\") per step.")
        .ToList();
}
```

**What goes wrong.**

- Every test fails with the same message. That is no failure of the tests: the session did not start, and the message says why ([16 Troubleshooting](16-troubleshooting.md#every-test-fails-at-once)).
- A test is Blocked. The product was not reached: no user or no browser was free ([16 Troubleshooting](16-troubleshooting.md#blocked-tests)).
- An example of this guide no longer matches its source. The guide's check, `GuideExcerptTests` in the category `Checks`, names the chapter, the line and the first line that differs: `…: the fence differs from <path>#<selector>: line … has "…" where line … of the source has "…"`. Copy the declaration from the source again, from its first attribute to its closing brace. A link that no longer resolves fails `GuideLinkTests` with the chapter, the line and the link: `…: <link>: <page> has no heading #<anchor> (…)`.

**Reference.** [16 Troubleshooting](16-troubleshooting.md), and the suites' own tables: [the admin UI's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#troubleshooting), [the CLI's](../../../../Platform/Cli.AutomationTests/automation-tests.md#troubleshooting) and [the journeys'](../../../../Platform/Journeys.AutomationTests/automation-tests.md#troubleshooting).

## Try it

Run the target-free checks of the three suites, as CI does. They need no target and no secret:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"
dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"
```

## Where to go next

- [15 Extending the platform](15-extending-the-platform.md): writing a provider of a test management system, a recording store, a reviewer, a browser or a sign-in flow.
- [16 Troubleshooting](16-troubleshooting.md): the messages of the checks, the settings and the run, and what each one means.
