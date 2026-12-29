# 05 Test data

## What you will learn

How a test gets data that is new in every run and that still repeats when you need to reproduce a failure. The rules that let many runs share one deployed target: the data is kept, every name is unique and names its run, and a test that changes what the whole project shares works in a project of its own. How the generated names become placeholders, so that the outputs of two runs compare equal.

## `SeededData` and the run's seed

**The problem.** A test against a deployed target cannot use fixed names: the target keeps what earlier runs created, so a fixed key exists already the second time. Random names solve that, but then a failure that depends on its data cannot be repeated.

**The concept.** Every attempt of a test gets `Data`, a `SeededData`. Its seed combines three values: the session seed, the test's id and the attempt. The session seed is `Execution:Seed` when it is set, and a random number otherwise; the session logs it at its start. The combination is a stable hash (`StableHash.Combine`), the same in every process and on every machine. So for one session seed a test gets the same data whatever the order of the tests, the parallelism or the machine. A retry is a new attempt and gets fresh data. `SeededData` gives `Word()`, `Slug(prefix, words)`, `Sentence(max)` and `Hex(n)`, and Bogus' `Faker` and `Random`, all from that seed.

**Example.** The session makes the data of each attempt:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/AutomationSession.cs#AutomationSession.CreateData -->
```csharp
public SeededData CreateData(TestIdentity test, int attempt = 1)
{
    ArgumentNullException.ThrowIfNull(test);
    return new SeededData(Seed, test.Id, attempt);
}
```

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Data/SeededData.cs#SeededData.SeededData -->
```csharp
public SeededData(int sessionSeed, string testId, int attempt = 1, string locale = "en")
{
    ArgumentException.ThrowIfNullOrWhiteSpace(testId);

    SessionSeed = sessionSeed;
    TestId = testId;
    Attempt = attempt;
    Seed = StableHash.Combine(sessionSeed, testId, attempt);
    Random = new Randomizer(Seed);
    Faker = new Faker(locale) { Random = Random };
}
```

The library's own test of the rule:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/test/Data/SeededDataTests.cs#SeededDataTests.AnotherTest_AnotherSessionSeed_OrARetry_GenerateOtherData -->
```csharp
[Fact]
public void AnotherTest_AnotherSessionSeed_OrARetry_GenerateOtherData()
{
    var data = Generate(new SeededData(42, TestId));

    Generate(new SeededData(42, TestId + "2")).ShouldNotBe(data);
    Generate(new SeededData(43, TestId)).ShouldNotBe(data);
    Generate(new SeededData(42, TestId, attempt: 2)).ShouldNotBe(data);
}
```

**What goes wrong.**

- The seed does not repeat a run's names whole. The run id is part of every generated name and differs per run ([Names are unique](#names-are-unique)); the seed repeats the rest: the hex digits, the words and the values.
- The data depends on the test's id ([14, Stable ids and seeds](14-validating-changes.md#stable-ids-and-seeds)). A renamed test, class or namespace gets other data for the same seed. A variant of JSON models keeps its id when its file is reordered ([10](10-scenario-models.md)).
- `System.Random`, `Guid.NewGuid()` and Bogus' global `Randomizer.Seed` ignore the session seed, so their values do not repeat. The global seed is also shared by the tests that run in parallel.
- To repeat a run's data you need its seed. It is on the terminal of `dotnet run`, as `ui-automation: UI automation run <run id> '<run name>': seed <seed> (Execution:Seed repeats the data), …`, in the run's properties in `results.jsonl`, and in the reports, such as Testiny's run description and comments. `dotnet test` prints the output of a module only when it fails.

**Reference.** [`Execution`](../readme.md#execution) (`Seed`), [Tests: `UiTest`](../readme.md#tests-uitest) (`Data`, and the ids that key the data seeds).

## Generated values with Bogus

**The problem.** A test needs more than names: sentences, numbers, documents, e-mail addresses. Each value written by hand is one more value that is the same in every run. And each suite needs values that keep its application's rules, such as the characters a key may have.

**The concept.** `SeededData` carries a Bogus `Faker` and its `Randomizer`, `Data.Faker` and `Data.Random`, seeded per attempt. A suite builds its own generators on top of them: a class that takes the test's `SeededData` and knows the application's rules. The admin suite's is `PlatformData` (keys, slugs, titles, descriptions, e-mail addresses), the CLI suite's `CliData`. The suite's base class creates it once per attempt, so it uses the attempt's seed:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformTest.cs#PlatformTest.PlatformData -->
```csharp
protected PlatformData PlatformData => platformData ??= new PlatformData(Data, Session.RunId, Target.EmailDomain, Placeholders);
```

**Example.** A generator mixes a name of the run with values from Bogus, a sentence here, and keeps the application's limit:

<!-- excerpt: src/Platform/UI.Admin.Automation/src/Data/PlatformData.cs#PlatformData.Description -->
```csharp
public string Description(int maxLength = MaxDescriptionLength)
{
    ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, MaxDescriptionLength);

    var suffix = $" ({RunSlug})";
    ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, suffix.Length + 10);
    return Data.Sentence(maxLength - suffix.Length) + suffix;
}
```

**What goes wrong.**

- A `new Faker()` of its own, without `Random = Data.Random`, ignores the seed.
- Bogus' list of lorem words has only 181 words, so two words alone collide often. The generators put random hex digits before the words ([Names are unique](#names-are-unique)).
- A value that must not be predictable does not come from the seed. `PlatformData.RsaPublicKeyPem` makes a new RSA key with `RSA.Create`, because nothing needs to repeat it.
- A generated value that breaks a rule of the application fails the test with the application's validation error, not with a message of the test. Keep the rules in the generator: `PlatformData` keeps the Platform's names to 2 to 63 of `a-z`, `0-9` and `-`, and a key of the values store without `-`.

**Reference.** [Tests: `UiTest`](../readme.md#tests-uitest) (`Data`), the admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules), the CLI suite's [Data and secrets](../../../../Platform/Cli.AutomationTests/automation-tests.md#data-and-secrets).

## Data is kept

**The problem.** A test that deletes what it created hides the bugs of deletion behind its cleanup. It fails half-way and leaves half-deleted data, and it needs rights that the users of most cases do not have. A target that never holds much data also hides the bugs of growth.

**The concept.** The tests create what they act on and delete nothing that their case does not delete, except the disposable projects and organizations ([A disposable project for destructive tests](#a-disposable-project-for-destructive-tests)). The data of a run stays on the target, and the growing data set is intended load. Because every generated name carries its run ([Names are unique](#names-are-unique)), the data of a run can be found and attributed. The CLI suite deletes the machines that a test created for itself at the end of the test. The admin suite has a maintenance test, `AutomationDataTests.PurgeAutomationData` (category `Maintenance`, `[Serial]`), which deletes the annotation roots of earlier runs from the target's view. It runs only when a run asks for it with `Maintenance:Purge=true`, never on the mock, and it takes only the roots of other runs that are older than `Maintenance:OlderThanHours`.

**Example.** The committed defaults of the purge:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.json#$.Maintenance -->
```json
{
  "Purge": false,
  "OlderThanHours": 72,
  "BudgetSeconds": 120
}
```

What the purge may take: a root named like the generated data of a run, and not of the run that purges:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Maintenance/AutomationDataTests.cs#AutomationDataTests.IsOfEarlierRun -->
```csharp
private bool IsOfEarlierRun(Root root)
{
    return GeneratedName().IsMatch(root.Name) && !root.Name.StartsWith($"{PlatformData.RunSlug}-", StringComparison.Ordinal);
}
```

**What goes wrong.**

- A test that expects an empty view, or counts everything in it, fails on a target that earlier runs filled. Look only at the test's own data: filter by its names.
- The project settings are saved for everyone and stay. A test that saves them in the target's project changes what every later test sees, and many tests expect the defaults. Save them only in a disposable project ([A disposable project for destructive tests](#a-disposable-project-for-destructive-tests)).
- The purge without its setting is skipped with `Maintenance: nothing is deleted unless a run asks for it with --test-parameter Maintenance:Purge=true (or UITESTS_Maintenance__Purge=true).` On the mock it is skipped with `Maintenance: the mock keeps no data beyond its page, so there is nothing to purge.`
- `Maintenance:OlderThanHours` below 1 fails the settings: `Maintenance:OlderThanHours 0 is less than 1; the purge takes the automation data of earlier runs older than this many hours, e.g. 72 (not 0: another run may be working in the view).`
- The purge does not touch the key values or the views of `Target:RoleProjects`. The disposable projects and organizations that a cleanup left behind have maintenance tests of their own: `AutomationDataTests.PurgeDisposableTargets` in the admin suite, `DisposableTargetMaintenance` in the CLI suite.

**Reference.** The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules), the CLI suite's [Data and secrets](../../../../Platform/Cli.AutomationTests/automation-tests.md#data-and-secrets).

## Names are unique

**The problem.** Runs share a target, and the tests of one run share it with each other, in parallel and with retries. Two tests that generate the same name meet each other's data. A name that does not say its run cannot be attributed, and the purge cannot tell it apart.

**The concept.** Every generated name starts with its run: `at-<runId>` in the admin suite and `cli-<runId>` in the CLI suite. The run id is `yyyyMMdd-HHmmss-xxxx`, the time of the start and four random characters. Four random hex digits come next, then words: `at-20261031-142233-k3x9-prj-1f2e-dolor-amet` is a project of the admin suite. The hex digits keep the names of a run unique after the cuts to the application's limits, 40 characters for a part of an annotation key and 63 for a name. A format that allows other characters keeps the same parts in its own form: a key of the values store has no `-`, so it is `at_20261031_142233_k3x9.dolor_1f2e`. To find a run's data on the target, search for `at-<runId>` and for `at_<runId>` with `_` for `-`.

<!-- excerpt: src/Platform/UI.Admin.Automation/src/Data/PlatformData.cs#PlatformData.Slug -->
```csharp
public string Slug(string? kind = null)
{
    var prefix = string.IsNullOrWhiteSpace(kind) ? RunSlug : $"{RunSlug}-{kind}";
    return Cut(Data.Slug($"{prefix}-{Data.Hex(HexLength)}"), MaxNameLength);
}
```

<!-- excerpt: src/Platform/UI.Admin.Automation/src/Data/PlatformData.cs#PlatformData.KeyValueKey -->
```csharp
public string KeyValueKey(string? name = null)
{
    return Named("kv", $"{Prefix}_{RunId.Replace('-', '_')}.{name ?? $"{Data.Word()}_{Data.Hex(HexLength)}"}");
}
```

**What goes wrong.**

- A name written by hand, such as `rst.test`, exists on the target from the second run on. The create fails, or the test meets another run's data.
- A test or a page object that finds data in a state that the test did not create can throw the runtime's `DataConflictException`. `[ConfiguredRetry]` never retries it, so a bug of idempotency fails at once instead of passing on a second attempt with fresh names.
- A name cut to a limit loses its end. Put what keeps it unique before the cut, as the generators do with the hex digits.

**Reference.** The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules), [Retries](../readme.md#retries).

## Generated names in the output

**The problem.** The run id is in every generated name, so the names differ in every run. The product prints them: in a grid, in a table of `sform`, in a message. The output models of two runs of one test would then differ in every line that names one, and the diff of a pull request would show only that noise ([09, The input and output models](09-recordings.md#the-input-and-output-models)).

**The concept.** A generator names what it returns. `PlatformData` and `CliData` take the attempt's `PlaceholderMap`, and each key and name they generate gets an automatic placeholder of its kind, numbered from 1 per kind in the order of generation: `<rst-1>`, `<prj-1>`, `<kv-2>`. The output model writes the placeholder in place of the value, and a model of the test can name the value too ([10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill)). Registering draws nothing from the seed, so the data stays as it was.

| Generator | Kind | Suite |
|---|---|---|
| `OrganizationName` (CLI), `OrganizationKey` (admin) | `org` | Both |
| `ProjectName` (CLI), `ProjectKey` (admin) | `prj` | Both |
| `ViewName` | `view` | Both |
| `MachineName` | `mach` | Both |
| `AnnotationKey` | Its type code: `rst`, `sbt`, `unt`, … | Both |
| `AnnotationPart`, also when `AnnotationKey` calls it | `part` | Both |
| `KeyValueKey` | `kv` | Both |
| `LabelName` | `label` | Both |
| `Value`, `EnvironmentPrefix` | `value`, `prefix` | CLI |
| `RecipientId`, `Email` | `recipient`, `email` | Admin |

- A key and its parts both get a name, because the product also prints a bare part, in a tree for example. The longest value is replaced first, so a whole key shows as `<rst-1>` and a part alone as `<part-1>`.
- `SecretValue` is never registered. It is a secret, which goes to `AddSecret` and shows as `***`.
- Titles, descriptions, texts and documents are not registered. The fixed seed of the recordings repeats them, and the run id in them becomes `<run>`.
- More names come from the suites' base classes: `CreateDisposableProjectAsync` names its project `<disposable-project>` in every suite (the journeys call it through `Organization`), and the CLI suite names the device code of a sign-in `<user-code>`, its working folder `<work>` and the home of `sform` `<home>` (a fresh home `<home-1>`).

**The seed of the recordings.** The `recording` profiles of both suites fix `Execution:Seed` at 4711, so the words of generated names and texts are the same in every recording. The widths of the columns in `sform`'s tables depend on these names, so a placeholder alone would not make two outputs equal. The run id stays random, so the names stay unique on a target. A second attempt has another seed, so a recording of a passed second attempt may differ in its words.

**Example.** The admin suite's generators register through one method:

<!-- excerpt: src/Platform/UI.Admin.Automation/src/Data/PlatformData.cs#PlatformData.Named -->
```csharp
private string Named(string kind, string value)
{
    return placeholders?.Next(kind, value) ?? value;
}
```

The CLI suite's `recording` profile:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.recording.json#$.Execution -->
```json
{
  "Seed": 4711
}
```

**What goes wrong.**

- A name that the test builds itself, without a generator, keeps its text in the output, except the run id in it, which becomes `<run>`. Name it with `Placeholders.Set` when the product prints it.
- Keys that a test generates at the same time, under `Task.WhenAll`, get their numbers in another order in each run. Name them with `Set` ([10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill)).
- A value under 4 characters never becomes its placeholder, as the redaction leaves short texts alone. The same holds for the target's view `default`, a word of many texts of the product.
- Two runs without the fixed seed, such as two runs of the `dev` profile alone, differ in their words, so a diff of them with `OUTPUT_DIFF_BASE` shows those words. Compare runs of the `recording` profile.

**Reference.** [Placeholders and `Fill`](../readme.md#placeholders-and-fill) in the reference, and its [`Output`](../readme.md#output) settings.

## A disposable project for destructive tests

**The problem.** Some cases change what the whole project shares: its default time zone, its date format, the names of its annotation types. In the target's project such a change breaks every later test that expects the defaults, and nothing resets the target's project.

**The concept.** Such a test creates a project of its own in the target's organization and acts in it. It calls `CreateDisposableProjectAsync()` as an Owner of the organization (`[UserRole(Role.Owner)]`), and it carries `[DisposableProject]`, which adds the category `DisposableProject`. The project gets a generated name (`PlatformData.ProjectKey()`, `at-<runId>-prj-…`; `cli-<runId>-prj-…` in the CLI suite). Both suites' helpers create it through the shared step `OrganizationSteps.CreateDisposableProjectAsync` ([12, Business actions as step classes](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes)), which writes its key into the report's properties as `disposableProject`, in the one form `<organization>.<project>` that `sform -p` takes, and names the generated name `<disposable-project>` in the models and outputs. On a deployed target the suite deletes the project and asks for its purge when the test ends (`DeleteDisposableTargetAtCleanup`), through the API in the admin suite and with `sform account points delete --purge-now` in the CLI suite; the mock's data is gone with its page. A test that deletes an organization creates one of its own with `CreateDisposableOrganizationAsync()`, which is deleted and purged the same way. In the catalogues' Mode column this is P ([07, Catalogues](07-cases-and-test-management.md#catalogues)); `SettingsSharedTests.Settings_DefaultTimeZone_NewAnnotationStartsInIt` is one such test.

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Attributes/DisposableProjectAttribute.cs#DisposableProjectAttribute -->
```csharp
public sealed class DisposableProjectAttribute() : CategoryAttribute(PlatformCategories.DisposableProject);
```

The admin suite's helper registers the deletion of the project, gives the step its surface, the organization overview, and returns the routes of the new project. It generates the name itself, unless creating the project is a step of the test's case: then the name is in the test's input model ([10, Scenario models](10-scenario-models.md)) and the test passes it as `project`. The cleanup deletes only what the run generated: `DeleteDisposableTargetAtCleanup` refuses any other name, so a project that people use can't be deleted because its name stands in a model.

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformTest.Helpers.cs#PlatformTest.CreateDisposableProjectAsync -->
```csharp
protected async Task<AppRoutes> CreateDisposableProjectAsync(string? description = null, string? project = null)
{
    var routes = AppRoutes.For(Target);
    var organization = new OrganizationSteps(Scope, Target, new OverviewProjectCreator(App, routes, description));
    var key = project ?? PlatformData.ProjectKey();
    if (User.HasRole(PlatformRoles.Owner))
    {
        // before the create, so a project whose page fails to open goes too, and a key that is not of this run creates
        // nothing; a cleanup finds one never created gone
        DeleteDisposableTargetAtCleanup($"{Target.Organization}.{key}");
    }

    var created = await organization.CreateDisposableProjectAsync(key);
    return routes with { Organization = created.Organization, Project = created.Project, View = AppRoutes.DefaultView };
}
```

**What goes wrong.**

- A test without an Owner fails at once: `A disposable project needs an Owner of Target:Organization 'ui-tests', and Users:Pool:4 (u-…) is none; mark the test [UserRole(Role.Owner)].`
- A fixed name in the model, such as `"project": "billing"`, or a placeholder that the test did not set. The helper throws before it creates anything, also on the mock: `'acme.billing' is no project or organization of this run (at-<runId>-…), so the cleanup must not delete it. …`. Generate the name and set the placeholder.
- A delete and a purge need a sign-in within the API's step-up window (`Auth:StepUp:MaxAge`, 10 minutes by default). A cleanup later than that does not fail the test: it logs `the disposable target … is left to the maintenance purge (PurgeDisposableTargets)` (the CLI suite: `The maintenance purge removes it later`), and the project stays until a run with `Maintenance:Purge=true`. To create none, run without these tests: `--treenode-filter "/**[Category!=DisposableProject]"`.
- The journeys delete no project themselves. Theirs carry the admin suite's names, so `PurgeDisposableTargets` removes them too.
- In the CLI suite, `CreateDisposableProjectAsync` creates the project through `sform account points create` in a pseudo terminal, so a test of a disposable project there needs one.

**Reference.** The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules) and [The catalogue](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-catalogue) (the modes), the CLI suite's [Attributes](../../../../Platform/Cli.AutomationTests/automation-tests.md#attributes).

## Own data, a shared fixture or a disposable project

**The problem.** A test can get its data in three ways, and each costs something else. Its own data costs time and stays in the target. A shared fixture is built once, but every test that reads it fails when its set-up fails. A disposable project has to be created, deleted and purged, and it needs an Owner.

**The concept.** Choose by what the test does with the data:

- **The test creates or changes data in the target's project:** its own data, with generated names. This is the default, and most tests take it.
- **The test only reads a setup that other tests read too:** a shared fixture ([12, Fixtures shared by key](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key)). The cases 251 to 255 of the CLI suite read one view with 16 annotations, `annotation-queries`, which an Editor creates once per run. A test that writes to what it reads takes its own data instead.
- **The test changes what the whole project shares,** such as its settings or the names of its annotation types: a disposable project ([A disposable project for destructive tests](#a-disposable-project-for-destructive-tests)).

**What goes wrong.**

- A test that writes to a shared fixture changes what the other tests of its key read, in an order that differs from run to run.
- A test that reads a fixture and sits in a class with tests that do not: those tests wait for the set-up too and fail with it. A class that takes a fixture holds only tests that read it.

**Reference.** [Shared fixtures](../readme.md#shared-fixtures) in the reference, the CLI suite's [Shared fixtures](../../../../Platform/Cli.AutomationTests/automation-tests.md#shared-fixtures).

## Try it

The tests of `SeededData` need nothing, no target and no browser: the same data for the same seed and test, other data for another test, another seed or a retry.

```bash
dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test --filter-class "*SeededDataTests"
```

The maintenance tests need nothing either: on the mock profile they are skipped when the tests are registered, before a session starts, so the mock need not run. TUnit's HTML report in the suite's `TestResults/` shows the reason.

```bash
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Maintenance]" --test-parameter Maintenance:Purge=true
```

A seed repeats the data. This needs the mock build of [03](03-browser-tests.md#try-it), no secret. Run it twice:

```bash
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/AnnotationBulkCreateTests/Annotations_CreateResponsibility_AppearsInGrid" --test-parameter Execution:Seed=1383911092 --test-parameter Execution:Trace=Always
```

In both traces, step 3 fills "Keys" with a key `rst.at-<runId>-<hex4>-<word>-<word>`. The run id differs; the hex digits and the words are the same.

## Where to go next

- [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md): the categories such as `DisposableProject` and `Maintenance`, `[Serial]` and the retries.
- [10 Scenario models](10-scenario-models.md): the id of a variant, which keys its data, and the placeholders of a model.
- [09 Recordings](09-recordings.md#the-input-and-output-models): the input and output models, where the placeholders show.
- [16 Troubleshooting](16-troubleshooting.md): the messages of the checks and the settings.
