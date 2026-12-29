# 10 Scenario models

## What you will learn

How one test method runs a family of cases, with its variants kept as data in a JSON file next to the class. What the file holds, the data its variants share, how `JsonModels` turns it into TUnit's data rows, and how each variant gets an id and a case of its own. How a model names the keys a test generates, and how the test fills them in. What a single test gains from a model, what counts as its data, and how a test without data says so. When a family of tests should become one method, and when it should not.

## A test as data plus steps

**The problem.** The CLI suite had three restore tests, one per kind of schema: `type`, `annotation` and `descendant`. They had the same four steps. They were nearly identical: only a noun, the address of the schema and the annotation that holds the configuration differed. A fix in one copy had to be made in all three.

**The concept.** A scenario model is a test written as one method plus data. The names of its parts, as the rest of the guide and the code use them:

- **The steps** stay in C#, in one test method.
- **The model file**, `<Class>.json` next to the class, holds the data. The code and the other chapters call its contents the class's **JSON models**.
- **A variant** is one entry of the file: one run of the steps, with a name of its own.
- **The model** is the record that a variant binds to, such as `SchemaRestoreModel`: immutable, and the method's only parameter.

Each variant binds one model, and is one run of the steps and, in the CLI suite, one case. The model holds the data that differs, such as the annotations a variant creates, and the method computes the rest from it, in one place. The model binds strictly through System.Text.Json: camelCase names, no unknown property, every required parameter, no `null` for a property that is not nullable, enum values as their camelCase names, and numbers as numbers.

**Example.** The model of the restore test, and the kind it carries:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreModel.cs#SchemaRestoreModel -->
```csharp
public sealed record SchemaRestoreModel(SchemaKind Kind, string[] Annotations, string[] Address, string Configured, SchemaVersions Schemas, JsonObject Configuration);
```

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaKind.cs#SchemaKind -->
```csharp
public enum SchemaKind
{
    Type,
    Annotation,
    Descendant,
}
```

**What goes wrong.**

- A value that does not bind, such as a misspelled kind. The problem names the file, the method, the variant and the path in the model. The message is System.Text.Json's, so it names the record and not the enum: `SchemaRestoreTests.json: Schema_Restore[1] (annotation): $.kind: The JSON value could not be converted to _42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreModel.`
- A model whose constructor refuses a value. It is a problem of the variant: `<Type> refused the model: <exception type>: …`. The admin suite states the rules of its values this way ([A value the test relies on](#a-value-the-test-relies-on)).
- A test that changes its model. TUnit calls the source once per process and passes the instance it yielded to the test, so a test must not change it. Keep the model an immutable record.

**Reference.** [Variants from JSON models](../readme.md#variants-from-json-models); the plan was [Scenario Models as Data](../specs/2026-12-19%20Scenario%20Models%20as%20Data.md).

## The model file and its descriptors

**The problem.** The variants need a place that the build carries with the tests. Each variant needs a name that stays when the file changes, and a way to say which case it is, to be skipped, or to carry a label.

**The concept.** The variants of a class are in `<Class>.json`, next to `<Class>.cs`, embedded without `DependentUpon`. MSBuild then names the resource after the project's root namespace, the folders and the file. That is the class's full name plus `.json` while the namespace mirrors the folders, the rule of both suites. One item in the project embeds every model file:

```xml
<EmbeddedResource Include="Tests\**\*.json" />
```

The root of the file is an object keyed by the names of `[Test]` methods. Each value is a non-empty array of variants, or an object with that array as `$variants` and the data every variant shares as `$shared` ([Shared data](#shared-data)). In a variant, the keys that start with `$` are its descriptors, and the other keys are its model:

- `$name` is required: lowercase words joined by hyphens, at most 40 characters, unique in the method. It names the test `<Method>(<name>)`.
- `$case` is optional: a positive integer or a non-empty string. It is the variant's case.
- `$labels` is optional: an array of strings, the variant's categories.
- `$skip` is optional: the reason, and TUnit skips the variant.

Comments and trailing commas are allowed. A key twice in one object is an error, at any depth.

**Example.** The whole model file of the pilot. Each variant links its Testiny case:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.json -->
```jsonc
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

The other two descriptors, from a fixture of the TUnit adapter's tests:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/test/Fixtures/VariantTests.json#$.Restore -->
```json
[
  { "$name": "type", "$case": 491, "kind": "type" },
  { "$name": "annotation", "$labels": ["Smoke", "Nightly"], "kind": "annotation" },
  { "$name": "descendant", "$skip": "Not yet.", "kind": "descendant" }
]
```

**What goes wrong.**

- A variant without a name: `SchemaRestoreTests.json: Schema_Restore[2]: $name is missing.`
- A descriptor that does not exist, such as `$title`: `SchemaRestoreTests.json: Schema_Restore[0] (type): $title is not a descriptor; the descriptors are $name, $case, $labels and $skip.`
- A label that is a category of the framework. `[Elementary]` and `[Serial]` do more than add a category, so the method's attributes decide them for all its variants: `SchemaRestoreTests.json: Schema_Restore[0] (type): $labels[0] is "Elementary", a category of the framework (Elementary, Serial, Maintenance, Area-…) that the method's attributes decide for all its variants.`
- A file that is not embedded, or embedded with `DependentUpon`. The problem names the resource it expected, lists a resource that looks like it, and ends with the fix: `Put SchemaRestoreTests.json next to SchemaRestoreTests.cs, in the folder of the class's namespace, and embed it without DependentUpon: <EmbeddedResource Include="Tests\**\*.json" /> in the project.`

**Reference.** [The file](../readme.md#the-file) and [Errors](../readme.md#errors) in the reference.

## Shared data

**The problem.** The three variants of the restore test write the same two versions of a schema and the same configuration. In an array of variants each one would repeat them, and a fix in one copy would have to be made in all three: the problem that the variants were made to solve.

**The concept.** A method's value can be an object with two keys. `$variants` is the array of variants. `$shared` is an object of the model keys that every variant of the method has:

- The merge is shallow: a variant's key replaces the shared key of the same name whole, also when both are objects.
- The merged model has the shared keys first, in their order. An override takes the place of its shared key, and the variant's own keys follow.
- `$shared` holds model keys only, no descriptors.
- A variant's location stays `Method[index]`, with its index in `$variants`.
- The variant's model is the merged model, so its binding, its `ModelHash`, its input model and the tools of the recordings see its whole data. A variant with `$shared` has the hash of the same model written out.

The array form stays valid. Use the object when the variants share data.

**Example.** The shared data of the restore test: version 1 of the schema requires `req`, version 2 does not, and the configuration lacks it:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.json#$.Schema_Restore.$shared -->
```json
{
  "schemas": {
    "v1": { "type": "object", "properties": { "req": { "type": "string" } }, "required": ["req"] },
    "v2": { "type": "object", "properties": { "req": { "type": "string" } } }
  },
  "configuration": { "a": 1 }
}
```

The two versions bind to a record of their own, a property of `SchemaRestoreModel`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaVersions.cs#SchemaVersions -->
```csharp
public sealed record SchemaVersions(JsonObject V1, JsonObject V2);
```

**What goes wrong.**

- A descriptor in `$shared`: `SchemaRestoreTests.json: Schema_Restore: $shared: $case is a descriptor; $shared holds model keys only.`
- Another key beside the two: `SchemaRestoreTests.json: Schema_Restore: $variant is not a key of a method; the keys are $shared and $variants.`
- An object without its variants: `SchemaRestoreTests.json: Schema_Restore: $variants is missing.`
- A variant's key that differs from a shared key only in case. The model binds names in any case, so both would bind to one property: `SchemaRestoreTests.json: Schema_Restore[0] (type): Configuration and the shared key configuration differ only in case.`
- A shared value that does not bind. The binding knows only the merged model, so the problem comes once per variant: three lines for one mistake.

**Reference.** [The file](../readme.md#the-file) (its shared keys) and [Errors](../readme.md#errors) in the reference.

## `JsonModels`

**The problem.** TUnit runs one method over the rows of a `[MethodDataSource]`. It names, skips and categorizes a row only through `TestDataRow<T>`. Reading, checking and binding the file in every test class would be the same code many times.

**The concept.** `JsonModels.Read<TModel>(testClass, method)` returns one `TestDataRow<TModel>` per variant, in the order of the file. A row has the bound model, the `DisplayName` `<method>(<$name>)`, the `Categories` of `$labels` and the `Skip` of `$skip`. A test class gives it to TUnit through a one-line static method and `[MethodDataSource(nameof(…))]` on the test.

`Read` checks everything before it returns:

- the class's assembly has the resource;
- the file parses;
- every key of the file is a public `[Test]` method of the class or of a base class, and the method has a key;
- no `[DisplayName]` on the method, its class or the assembly replaces the names of the variants;
- every variant binds to `TModel`.

It throws every problem at once. TUnit then reports one failed test named after the method, with all the problems in its message, and no variant runs.

**Example.** The source of the restore test's variants. The test method carries `[MethodDataSource(nameof(Kinds))]` and takes a `SchemaRestoreModel`:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.cs#SchemaRestoreTests.Kinds -->
```csharp
public static IEnumerable<TestDataRow<SchemaRestoreModel>> Kinds()
    => JsonModels.Read<SchemaRestoreModel>(typeof(SchemaRestoreTests), nameof(Schema_Restore));
```

`--list-tests` then shows `Schema_Restore(type)`, `Schema_Restore(annotation)` and `Schema_Restore(descendant)`.

**What goes wrong.**

- Several problems. One failed test, `Schema_Restore`, with a `ScenarioModelException` whose message starts `2 problems in the JSON models:`, then a line `- SchemaRestoreTests.json: …` per problem. The run exits with code 2.
- A file without the method's key. The message names both forms: `SchemaRestoreTests.json: the file has no key Schema_Restore; its variants go in "Schema_Restore": [ { "$name": "…", … } ], or with shared keys in "Schema_Restore": { "$shared": { … }, "$variants": [ … ] }.`
- A key that is not a test, such as a helper method: `SchemaRestoreTests.json: <key> is not a public [Test] method of <full name of the class>.`
- A `[DisplayName]` on the class: `SchemaRestoreTests.json: Schema_Restore: [DisplayName] on the class SchemaRestoreTests replaces the names of its variants; a test with JSON models is named by their $name.`

**Reference.** [`JsonModels`](../readme.md#jsonmodels) in the reference.

## A variant's identity and case

**The problem.** TUnit's own id of a data row counts the rows. An id built from it moves when the rows are reordered, and the id keys the test's data seeds, its artifact folder and its line in `results.jsonl`. And a `[TestCase]` belongs to a method, so every row would report to the same case.

**The concept.** `TestIdentityFactory` finds the variant of a test by its class, its method and its display name. The order of the rows does not matter.

- **The id** is a test's id ([14, Stable ids and seeds](14-validating-changes.md#stable-ids-and-seeds)) whose display name is the variant's, `<Method>(<name>)`, without the positional hash that other data rows get. A variant keeps its seeds, its artifact folder and its key in `results.jsonl` when the file is reordered or gets more variants.
- **The case** is the variant's `$case` when it has one. It replaces the `[TestCase]` of the method and of its class. A variant without `$case` takes those. A `$case` has no system, so it applies to every reporter.
- **What follows.** The plan of the run lists each variant with its `variant` and its case ([11 The plan of a run](11-the-plan-of-a-run.md#the-plan-file)), and each variant's result goes to its own case. A recording takes the steps of the variant's case and is published to it as a set of its own, `case-<id>-<yyyyMMdd>-<commit7>-<variant>`, so two variants that share a case have two sets ([09, Recording sets and their names](09-recordings.md#recording-sets-and-their-names)). Its QA review compares it with that case.

**Example.** A fixture of the TUnit adapter's tests, with the variants of `$.Restore` above. The class links case 56 and the method case 12:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/test/Fixtures/VariantTests.cs#VariantTests -->
```csharp
[TestCase(56)]
public sealed class VariantTests
{
    public static IEnumerable<TestDataRow<KindModel>> Kinds()
    {
        return JsonModels.Read<KindModel>(typeof(VariantTests), nameof(Restore));
    }

    [Test]
    [MethodDataSource(nameof(Kinds))]
    [TestCase(12)]
    public Task Restore(KindModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Task.CompletedTask;
    }
}
```

`Restore(type)` links case 491 only. `Restore(annotation)` has no `$case`, so it links 12 and 56, and its categories are its labels too, `Smoke` and `Nightly`. The display name, and through it the id, comes from the variant:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Scenarios/ScenarioVariant.cs#ScenarioVariant.DisplayName -->
```csharp
public string DisplayName => $"{Method}({Name})";
```

**What goes wrong.**

- A renamed `$name`. The name is the identity, so the variant gets a new id, new seeds and a new artifact folder. Rename a variant only on purpose.
- A case that a passed and a skipped variant share. A case gets the worst result of the tests that link it, so it is SKIPPED.
- A filter by path for one variant. `--treenode-filter "/*/*/SchemaRestoreTests/*"` runs all three, and a path cannot pick one. A label of `$labels` can ([06 Selecting and shaping runs](06-selecting-and-shaping-runs.md)).
- In the CLI suite, a `[TestCase]` on the method. The catalogue check refuses it: `[TestCase] links 491; a method with variants has no [TestCase], each variant links its own case with "$case".` A `$case` of the wrong row: `$case is 490, the row's Testiny id is 491.`

**Reference.** [A variant's identity and cases](../readme.md#a-variants-identity-and-cases), and [07 Cases and test management](07-cases-and-test-management.md) for the case links.

## Placeholders and `Fill`

**The problem.** A test creates its own data, and the keys of that data differ in every run: they hold the run's id, so that two runs on one target never meet ([05, Names are unique](05-test-data.md#names-are-unique)). A model that lists the annotations a variant creates cannot hold such a key as text. And `sform` prints the keys, so the outputs of two runs would differ in every line that names one.

**The concept.** A model writes a generated value as a placeholder, such as `<rst>`. The test names the value it generates with `Placeholders.Set("rst", key)`, and then calls `Fill(declared)` once: a new instance of the record, with each `<name>` in its strings and property names replaced by its value. From then on the test uses the filled record. The declared one stays as it is, because TUnit passes the same instance to every attempt.

- **Names.** A name is a letter, then letters, digits and `-`. `Set` takes it without the angle brackets, and the model writes it with them.
- **Names the framework gives.** The scope names `<run>`, `<base-url>`, the target's `<organization>`, `<project>` and `<view>`, and the leased user's `<user>`. The suites' generators give every key they return an automatic name, such as `<rst-1>` ([05, Generated names in the output](05-test-data.md#generated-names-in-the-output)). A name from `Set` takes the value over from its automatic name, so the model can say `<rst>`.
- **Keys generated concurrently.** An automatic number counts in the order of registration. Keys that a test generates at the same time, under `Task.WhenAll`, get their numbers in another order in each run, so the test names each of them with `Set`.
- **Data, not expectations.** A model holds the test's parameters and the data it creates. What the product should answer stays in the checks of the code, next to the case's steps, and a model holds no logic, so it never becomes a second test language (decision 11 of [the plan](../tholistic-plan.md#decisions)).
- **The record of the attempt.** `input.json` keeps the model as declared, with its placeholders, and the value each placeholder took ([09, The input and output models](09-recordings.md#the-input-and-output-models)).

**Example.** The restore test names `<rst>`, and `<unt>` for the two kinds that need a unit, fills its model once, and writes what the model holds:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.cs#SchemaRestoreTests.Schema_Restore -->
```csharp
[Test]
[MethodDataSource(nameof(Kinds))]
[UserRole(Role.Owner)]
[DisposableProject]
[Covers("story schema type restore", "arg0", "--version", "-f", "--force", Variant = "type")]
[Covers("story schema annotation restore", "arg0", "--version", "-f", "--force", Variant = "annotation")]
[Covers("story schema descendant restore", "arg0", "arg1", "--version", "-f", "--force", Variant = "descendant")]
public async Task Schema_Restore(SchemaRestoreModel declared)
{
    ArgumentNullException.ThrowIfNull(declared);

    await CreateDisposableProjectAsync();
    var rst = Placeholders.Set("rst", CliData.ResponsibilityKey());
    if (declared.Kind != SchemaKind.Annotation)
    {
        Placeholders.Set("unt", CliData.UnitKeyOf(rst));
    }

    var model = Fill(declared);
    var target = SchemaTarget.Of(model.Kind, rst);
    foreach (var key in model.Annotations)
    {
        (await Sform(InProject("story", "set", key))).ShouldSucceed();
    }

    await WriteFileAsync("requires-req.json", model.Schemas.V1.ToJsonString());
    await WriteFileAsync("s.json", model.Schemas.V2.ToJsonString());
    (await Sform(Schema("set", "-i", "requires-req.json"))).ShouldSucceed().ShouldHaveVersion(1);
    (await Sform(Schema("set", "-i", "s.json"))).ShouldSucceed().ShouldHaveVersion(2);
    (await Sform(InProject(["story", "config", "set", model.Configured, .. InlineProperties(model.Configuration)]))).ShouldSucceed();

    await Step(1, $"Run sform story schema {target.Noun} restore --version 1");
    (await Sform(Restore("1"))).ShouldRefuseForConfiguration(model.Configured, View);
    (await Sform(Schema("get"))).ShouldSucceed().ShouldHaveVersion(2);

    await Step(2, $"Run sform story schema {target.Noun} restore --version 1 -f");
    (await Sform(Restore("1", "-f"))).ShouldSucceed().ShouldContain($"Restored v1 of {target.Subject} as v3.");

    await Step(3, $"Run sform story schema {target.Noun} restore --version 3");
    (await Sform(Restore("3"))).ShouldExitWith(CliExit.NoWorkNeeded).ShouldContain($"v3 is already the current version of {target.Subject}.");

    await Step(4, $"Run sform story schema {target.Noun} restore --version 2, then --version 1 --force");
    (await Sform(Restore("2"))).ShouldSucceed().ShouldContain($"Restored v2 of {target.Subject} as v4.");
    (await Sform(Restore("1", "--force"))).ShouldSucceed().ShouldContain($"Restored v1 of {target.Subject} as v5.");

    (await Sform(Schema("get"))).ShouldSucceed().ShouldPrintSchema(model.Schemas.V1.ToJsonString(), 5);

    // sform story schema <noun> <command> <address> <options>, in the project of the test.
    string[] Schema(string command, params string[] options) => InProject(["story", "schema", target.Noun, command, .. model.Address, .. options]);

    string[] Restore(string version, params string[] options) => Schema("restore", ["--version", version, .. options]);
}
```

Each run of `sform` goes into the output model of its step by itself, named by its command line with the placeholders, so a recording of the `type` variant has observations such as `sform story schema type restore unt --version 1 -p <organization>.<disposable-project> -v default`.

**What goes wrong.**

- `Fill` before `Set`. The `<rst>` stays as it is in the filled record, with one warning: `SchemaRestoreTests.json: Schema_Restore[0] (type): <rst> is no placeholder of the test, so it stays as it is.` The test then passes the text `<rst>` to `sform` as a key.
- A misspelled name in the model. It stays as it is too, and it may even pass: the page takes the text `<vlaue>`, and the test expects it back from the same model. In the admin suite a check without a target compares the names of every model with the names its test sets (`PlaceholderNamesCheck`).
- A key written out, such as `rst.billing`. It passes in the first run on a target, and the second run finds the annotation of the first. The same check of the admin suite reports an annotation key or an e-mail address without a placeholder, except in a test that runs on the mock only.
- `Fill` again after another `Set`. Each call returns a new instance, so the test has two records with different data. Fill once, after the last name the model needs.
- A name with its angle brackets: `Name the placeholder <rst> without the angle brackets: "rst".`
- Two property names that become one when filled. `Fill` throws a `ScenarioModelException` that names the variant and the path: `<location>: <path>: the keys <first> and <second> are both <filled> when filled.`
- A value under 4 characters. It fills, but it never becomes its placeholder in an output.

**Reference.** [Placeholders and `Fill`](../readme.md#placeholders-and-fill) and [Observations](../readme.md#observations) in the reference.

## One case with a model

**The problem.** A test hides its data. The keys it creates, the documents it pastes and the values it expects back are built between its clicks, so a reader has to work them out from the code. Its recording shows the page, and its **Model** tab only the names that the run generated.

**The concept.** A model is not only for a family of cases. A method with one variant keeps the steps in the code and the data in the file, and the data reads on its own. The rules are the same, with three habits:

- **The method keeps its `[TestCase]`.** The variant has no `$case`, so the link stays where every other test of the suite has it. A later variant with a case of its own names it with `$case`.
- **The model speaks the language of the case.** The case says `uxe.<s>.<r>.<c1>.<u>`, so the test names its generated parts `s`, `r`, `c1` and `u`, and the model writes the key like the case. The outputs of the recording then read like the case, too, because each value becomes its name again.
- **What follows from the data is computed from it.** A count of the created annotations or the value of a pair comes from the model. A text of the product, such as `Schema deleted`, stays literal in the step.

In the admin suite this is the rule, not a choice: every test of a case has a model, also one that creates a single key, or it says why it has none ([A test without data](#a-test-without-data)). A reader then finds the data of every test in the same place, and the **Model** tab of every recording shows what the test was given. The CLI suite uses models for its families only.

**Example.** The admin suite's test of an annotation's lineage creates a unit of execution and five executions, and the platform creates their ancestors. The model shows them at a glance:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationDetailTests.json#$.AnnotationDetail_Lineage_LinksAncestorsAndDescendants -->
```json
[
  {
    "$name": "six-executions",
    "unitOfExecution": "uxe.<s>.<r>.<c1>.<u>",
    "executions": ["exe.<s>.<r>.<c2>", "exe.<s>.<r>.<c3>", "exe.<s>.<r>.<c4>", "exe.<s>.<r>.<c5>", "exe.<s>.<r>.<c6>"]
  }
]
```

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationLineageModel.cs#AnnotationLineageModel -->
```csharp
public sealed record AnnotationLineageModel(string UnitOfExecution, string[] Executions)
{
    public string[] Executions { get; } = ModelValue.Require(
        Executions,
        Executions.Length >= 5,
        "must be at least 5, because the group shows 5 before \"Show all\"");
}
```

The record also holds a rule of its value ([A value the test relies on](#a-value-the-test-relies-on)).

The schema test's model holds the two versions it saves, and the test looks for the maximum of each version in the editor:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Modeling/ModelingSchemaTests.json#$.Schemas_VersionsAndDelete_KeepHistoryToRestore[0].schemas -->
```json
{
  "v1": { "type": "object", "properties": { "limit": { "type": "integer", "maximum": 5 } } },
  "v2": { "type": "object", "properties": { "limit": { "type": "integer", "maximum": 9 } } }
}
```

**What goes wrong.**

- A test that moves to a model gets a new name, `<Method>(<name>)`, and with it a new id, seed and artifact folder. Its recording set gets the variant's name, so its first recording has no base, and the output diff says `new`.
- The case snapshot still names the method without its variant. The narration check says so; read the snapshot again ([16 Troubleshooting](16-troubleshooting.md#the-checks-of-the-sources)).
- An expectation in the model, such as the text of a message. The step then no longer says what the product must show, and a change of the product gets fixed as a change of data. Keep it in the step.

**Reference.** [Placeholders and `Fill`](../readme.md#placeholders-and-fill), and [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) in the admin suite.

## What is data

**The problem.** A test is full of literals: keys, names of buttons, messages, numbers. When each author decides alone which of them go into the model, one model holds the text of a toast, and the next one leaves out the filter that the test types.

**The concept.** The model holds what the test gives to the product. The code holds how it gives it, and what the product must answer.

| In the model | In the code |
|---|---|
| What the test creates: annotation keys, key/value pairs, documents, names of projects, views and machines, titles, labels, e-mail addresses | Expected results: messages, headings, badges, counts of the product |
| What it enters: a filter, a search text, a date, the lines of an import, a made-up part of an address (an unknown section, the id of an invitation) | Names of controls, tabs, pages and routes, also of old ones |
| What it picks as its parameter: the role of an invitation, the level of a secret, the kind of a machine's credentials, a member of a project | The choices that a test walks through one after another to see what each does, without creating anything with one: the presets and the boxes of a dialog, the themes |
| The size of a generated text or key, and a day counted from today | What follows from the data: the test computes it |
| | The scenario of the mock and what it holds (its one pending invitation), time-outs, the size of the window, the texts of the steps |

- **A value that is entered and expected back is data once.** The model has it, and the check reads it from the model.
- **A generated value is a placeholder**, named as the case names it. A name of the target or the run (`organization`, `project`, `view`, `run`, `base-url`, `user`) is taken. `Set` with one of them would give two values one name: the outputs could not tell the test's project from the target's, and `Fill` would put in the generated one.
- **A size or an offset stays a number.** The test makes the text of 501 characters or computes the day. A date as a placeholder would rename every equal date of the page in the output model.
- **The place where a test works is no data.** The target's project is not in the model, and a disposable project is only when creating it is a step of the case. What the test itself puts into the mock, such as new versions of the agreements, is data.
- **The name of a control is no data, also when the test types it.** An action that the test runs by its name through the command palette (`App.RunCommandAsync("Pin the sidebar")`) stays in the code. A text typed into the palette to find a page or an annotation is a search, so it is data.
- **In doubt, ask what a second variant of the test would change.** That value is data, also when it is the label of an option or a box. What every variant would repeat is code: the setup the test needs, the one invitation or exhibition of the mock, and the options of a choice that the test goes through one after another.
- **An address of the app is no data, a made-up one is.** A test that opens an old link names a route. A test that opens a section, a tab or a type that does not exist enters that name, so the model has it.

**Example.** The audit filters of the admin suite: the secret that the test creates, a view that does not exist, and the two days of the date filters, counted back from today:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Monitoring/MonitorAuditTests.json#$.MonitorAudit_ApplyFilters_NarrowsEvents -->
```json
[
  {
    "$name": "yesterday-and-today",
    "secret": { "key": "<key>", "value": "<value>", "level": "Standard" },
    "missingView": "<missing-view>",
    "toDaysAgo": 1,
    "fromDaysAgo": 0
  }
]
```

**What goes wrong.**

- A name in the model that says the test instead of the data: `$name: "filters-narrow-events"` repeats the method. `yesterday-and-today` says what this variant has that another one would not.
- A model with one member called `Value`. Name the member after what it is (`Filter`, `Key`, `MissingView`), so the file reads without the code.
- A step's title built from the model. The title of `Step(n, "…")` is a fixed text that names the action, also where it repeats a value of the model. The narration check compares only the numbers of the steps with the case, so it would not find the difference. Change a value that a title quotes together with the title and the case.

**Reference.** [Placeholders and `Fill`](#placeholders-and-fill) above, and [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules) in the admin suite.

## A value the test relies on

**The problem.** The JSON looks free to change, but a test often works only with some values. A draft must differ from the saved value, a length must be one over the limit, a picked option must not be the default. With another value the test may still pass, and check nothing. Whoever edits the JSON does not see the test.

**The concept.** The record states the rule at the property, with `ModelValue.Require`: the value, the condition, and what the value must be. A wrong value then fails every run when the model binds, before the browser starts. `ScenarioModelsCheck` binds every variant without a target, so a pull request reports it too.

- **Which values need a rule.** Three kinds: a value with which the test passes without its check, a value with which it creates something that nothing cleans up, and a value with which it fails as if the product were wrong. A value that fails at its own step with a clear message needs none.
- **A rule is about the data, not about the product.** It compares values of the model, or a value with a limit that the case names. What the product answers stays in the checks of the test.
- **A rule holds for both forms of the model.** The record binds once with the placeholders of the file and once with the values of the run (`Fill`). `NewValue != Value` holds for `<a>` and `<b>`, and for the texts they become.

**Example.** The days of the audit filters. The secret's events are from today, so every earlier end finds none of them, and every earlier start finds them all. The test would pass with 7 days too, but only yesterday and today test the edge of the day:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Monitoring/AuditFilterModel.cs#AuditFilterModel -->
```csharp
public sealed record AuditFilterModel(AuditedSecretModel Secret, string MissingView, int ToDaysAgo, int FromDaysAgo)
{
    public int ToDaysAgo { get; } = ModelValue.Require(ToDaysAgo, ToDaysAgo == 1, "must be 1: the events are from today, so only yesterday tests the edge of the day");

    public int FromDaysAgo { get; } = ModelValue.Require(FromDaysAgo, FromDaysAgo == 0, "must be 0: the events are from today, so only today tests the edge of the day");
}
```

**What goes wrong.**

- A rule that only the comment of the record states. Nobody who edits the JSON reads it.
- A rule without its reason. `must be more than the 40 characters that the field keeps` tells the reader which values work. `must be 45` does not.
- A rule without a test. `ModelValueTests` puts a wrong value into the committed model for every rule and expects its message, so add a row for a new one.

**Reference.** [A test as data plus steps](#a-test-as-data-plus-steps) above, and the messages in [16, The checks of the sources](16-troubleshooting.md#the-checks-of-the-sources).

## A test without data

**The problem.** Some tests give nothing to the product. They open a page by its old link, look at it as a Reader, or sign out. An empty model would say nothing, and a test without one looks forgotten.

**The concept.** Such a test says so with `[NoInputModel("<reason>")]`, directly below its `[TestCase]`. The reason is one sentence that names what the test does. It holds only for a test that creates, enters and generates nothing, and picks nothing as its parameter. A test that needs one generated key, or types one filter, has data and gets a model. So does a test that opens one made-up address. A test that only walks through choices has none: one that clicks presets of a dialog one after another, reads the scopes that each sets and cancels says so in its reason.

A check without a target holds the suite to it: `ScenarioModelsCheck.UnmodelledTests` lists each test of a case that has neither a model nor a reason, or has both, and each variant of a case whose model holds no data. It also refuses a reason on a test that takes a parameter or has a data source. The attribute changes nothing in the run, and the recording selector leaves it out, so a new or a better reason asks for no new recording.

**Example.** The attribute of the admin suite, and a test that opens the sections of a project by their old links:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Attributes/NoInputModelAttribute.cs#NoInputModelAttribute -->
```csharp
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoInputModelAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
```

```text
[Test]
[TestCase(122)]
[NoInputModel("It only opens three old addresses of the project and looks at the sections they lead to.")]
[UserRole(Role.Admin)]
public async Task Routing_OldProjectLinks_OpenTheirSections()
```

**What goes wrong.** The check names the test and what to do:

- `<Class>.<Method> links a case, but has no input model and does not say why; give it an entry in <Class>.json (JsonModels.Read), or [NoInputModel("<reason>")] when it creates, enters and generates nothing, and picks nothing as its parameter.`
- `<Class>.<Method> has an input model in <Class>.json and [NoInputModel]; remove the one that is not true.`
- `<Class>.<Method> has [NoInputModel] without a reason; say in one sentence what the test does.`
- `<Class>.<Method> has [NoInputModel], but links no case; only a test of a case needs a model or a reason.`
- `<Class>.<Method> has [NoInputModel], but takes data (<parameters and data sources>); give it an entry in <Class>.json (JsonModels.Read) instead.`
- `<Class>.<Method> has an input model without data in <Class>.json (<variants>); give the variant what the test creates, enters, generates and picks, or remove the entry and say with [NoInputModel("<reason>")] what the test does.`

A test with a reason that starts to create something keeps its attribute. The check sees a parameter or a data source, but not a value written in the method. Look at the reason when you change such a test.

**Reference.** The exceptions of the admin suite are listed with their reasons in [Tests without an input model](../../../../Platform/UI.Admin.AutomationTests/test-cases.md#tests-without-an-input-model).

## When a family of tests becomes one method

**The problem.** Not every pair of similar tests is a family. A merge of tests that differ in a role, a mode of the catalogue or a step moves their differences into conditions inside one method. The method then reads as none of its cases, and its recording as none of them either.

**The concept.** Merge a family into one method with variants when all of these hold:

- the cases have the same steps, in the same order, and differ only in data;
- the method's attributes fit every variant: the role, the attributes of the catalogue's modes such as `[DisposableProject]`, `[Elementary]` and the `[Covers]`. They belong to the method, and `$labels` cannot change them;
- each variant is one case, and its steps can name its data, so its recording reads as its case.

Keep tests apart when they differ in anything else. The admin suite's most similar pair differs in the role, so it stays two tests.

Each suite has its own rules:

- **The CLI suite.** Every variant has a `$case`, and the method has no `[TestCase]`: one row of the catalogue is one case. The rows stay under the headings of their kinds in `test-cases.md`, and their Test cells name the method's class: `SchemaRestoreTests.Schema_Restore(type)`. `CatalogueTests.EveryAutomatedCase_MatchesItsRow` checks each variant against its row, without a target.
- **The admin suite.** A variant links its `$case`, or else the method's `[TestCase]`. Its four tools read the variants as tests: the narration checks hold the method's steps to each variant's case, the case snapshot names `<Class>.<Method>(<variant>)` (or `<Class>.<Method>` for a case that several variants share), and the recording selector and the freshness check take each variant with its model's hash ([09, The recording selector](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)). `ScenarioModelsCheck` (the test `ScenarioModelsTests.TheModelsOfTheAssembly_MatchTheirTests`, category `Checks`, no target) holds every embedded model file to its test: a key is a public `[Test]` method with `[MethodDataSource]` that takes its model as its only parameter, each variant binds to that model, no `$labels` is a category of the suite (`PlatformCategories`), every data source that returns `TestDataRow<…>` reads without an error, and the rows of a method with a key are the variants of that key, with their names and values, from one data source. A second test, `EveryTestOfACase_HasAModelOrSaysWhyNot`, asks every test of a case for its model or its reason ([A test without data](#a-test-without-data)). So far each model has one variant ([One case with a model](#one-case-with-a-model)); the suite has no family yet.

**Example.** What `sform` names per kind and the model does not hold, computed in one place from its kind:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.cs#SchemaTarget.Of -->
```csharp
public static SchemaTarget Of(SchemaKind kind, string rst)
{
    return kind switch
    {
        SchemaKind.Type => new SchemaTarget("type", "the schema for 'unt'"),
        SchemaKind.Annotation => new SchemaTarget("annotation", $"the schema for '{rst}'"),
        SchemaKind.Descendant => new SchemaTarget("descendant", $"the schema for 'unt' under '{rst}'"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No kind of schema."),
    };
}
```

The steps then name the kind, as each case's steps do: `Step(1, $"Run sform story schema {target.Noun} restore --version 1")`.

**What goes wrong.**

- A mode of the catalogue for one variant only, through a label. The CLI's catalogue check refuses its own categories: `$labels: "<label>" is a category of the CLI suite (…), which CliTest acts on; the method's attributes give it to all its variants.`
- A method that takes more than its model: `model: <method> takes <n> parameters; a method with variants takes its model as its only parameter.`
- A model file of the admin suite that does not match its test. `ScenarioModelsCheck` lists each problem with its file:
  - `<file>: <key> is not a public [Test] method of <class>.`
  - `<file>: <key> has no [MethodDataSource]; a test with JSON models takes its variants from JsonModels.Read.`
  - `<file>: <key> takes <n> parameters; a test with JSON models takes its model as its only parameter.`
  - `<file>: <method>[<index>] (<variant>): $labels: "PhoneOnly" is a category of the admin UI suite (…), which the suite acts on; …`
  - `<resource> is embedded, but the assembly … has no class <name>, so no test reads it; …`
  - `<Class>.<Method>: its data source <Class>.<Source> throws: <problem>`, for example when the file or the method's key is missing. TUnit gives such a test no category, so only this check finds it.
  - `<Class>.<Method>: its data source <Class>.<Source> does not return the variants of <file>: it returns <names>, and the file has <names>; …`: rows written in code, or a part of the variants, next to a key that nothing reads.
  - `<Class>.<Method>: its data source <Class>.<Source> returns other values than <file> for <names>; …`: rows changed in code under the names of the variants.
  - `<Class>.<Method>: its data source <Class>.<Source> is no static method that returns TestDataRow<…> or a collection of it, but <file> has the key <Method>; …`
  - `<Class>.<Method>: its data source <Class>.<Source> returns the variants of another test: …; JsonModels.Read takes typeof(<Class>) and nameof(<Method>).`, also when the other test is in another class.
  - `<file>: <key> has <n> data sources (…); a test with JSON models takes its variants from JsonModels.Read only.`

**Reference.** [A test with variants](../../../../Platform/Cli.AutomationTests/automation-tests.md#a-test-with-variants) and [The catalogue check](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check) in the CLI suite.

## Try it

List the variants of the CLI suite. It needs a build and nothing else:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests | grep Schema_Restore
```

Run the catalogue check, which compares each variant with its row. It needs no target and no secret:

```bash
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[Category=Coverage]"
```

See an error of the models. In `src/Platform/Cli.AutomationTests/src/Tests/Schemas/SchemaRestoreTests.json`, change `"kind": "annotation"` to `"kind": "annotaton"`, and run the catalogue check again (it builds first). `EveryAutomatedCase_MatchesItsRow` fails with the variant's problem, after `model:`. Put the value back.

Run the three variants against the local API. It needs a target: the `dev` profile, the API on `http://localhost:7071/api` (Aspire), the CLI pool's passwords in the user secrets, and Playwright's Chromium for the device page of the sign-in:

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/SchemaRestoreTests/*"
```

## Where to go next

- [11 The plan of a run](11-the-plan-of-a-run.md): the plan of a run lists the variants with their cases, and a comparison of two plans shows a variant that changed its case.
- [14 Validating changes with tHolistic](14-validating-changes.md#stable-ids-and-seeds): why a variant's id has to stay the same from run to run.
- [09 Recordings](09-recordings.md#the-input-and-output-models): the input and output models of each attempt, with the model as declared and the values of its placeholders.
- [16 Troubleshooting](16-troubleshooting.md), and the reference's [Variants from JSON models](../readme.md#variants-from-json-models).
