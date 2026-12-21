using System.Reflection;
using System.Text;
using _42.Platform.Cli.AutomationTests.Coverage;
using _42.Platform.Cli.AutomationTests.Tests.Schemas;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The rules of the command coverage and of the catalogue check on a small command tree built by hand (no sform, no
// catalogue): what a [Covers] path covers (aliases in the middle or at the end, help-only groups, the implicit -p of a
// context command), values in any form and case, the problems of a [Covers], the checks of coverage-exceptions.json and
// coverage-values.json, the strict loading of both files, and CatalogueCovers on rows like the catalogue's (a context case
// that lists a token once for many commands, a token listed twice for two commands); and the variants of JSON models in
// the catalogue: the forms and problems of the Test cell, a variant's case, its labels and its model (CatalogueVariants),
// the Covers of a method's variant rows as one row, and the gating of a method whose variants are all skipped.
[Category(CliCategories.SelfTest)]
public sealed class CoverageRulesSelfTests
{
    private const string Level = "Selftest.Level";
    private const string Mode = "Selftest.Mode";

    private static readonly MethodInfo AnyTest = typeof(CoverageRulesSelfTests).GetMethod(nameof(Resolve_AliasInThePath_CoversTheAliasAndTheLeaf))!;

    // The model of the sample variants (SampleModel), an enum like the pilot's SchemaKind.
    private enum SampleKind
    {
        One,
        Two,
    }

    [Test]
    public async Task Resolve_AliasInThePath_CoversTheAliasAndTheLeaf()
    {
        var resolved = Model().Resolve(Usage("story kv set", "arg0"));

        await Assert.That(resolved.IsValid).IsTrue();
        await Assert.That(Keys(resolved)).IsEquivalentTo(new[]
        {
            "storyteller|Alias|story",
            "storyteller kv set|Command|set",
            "storyteller kv set|Option|-p",
            "storyteller kv set|Argument|arg0",
        });
        await Assert.That(resolved.CommandTokens).IsEquivalentTo(new[] { "story", "set" });
    }

    // A path that ends with an alias covers the alias, not the command: "story kv create" is no case of set.
    [Test]
    public async Task Resolve_AliasAtTheEnd_CoversOnlyTheAlias()
    {
        var resolved = Model().Resolve(Usage("story kv create"));

        await Assert.That(Keys(resolved)).Contains("storyteller kv set|Alias|create");
        await Assert.That(Keys(resolved)).DoesNotContain("storyteller kv set|Command|set");
        await Assert.That(Keys(resolved)).DoesNotContain("storyteller kv|Command|kv");
        await Assert.That(resolved.CommandTokens).IsEquivalentTo(new[] { "story", "create" });
        await Assert.That(resolved.LeafWord).IsEqualTo("create");
    }

    [Test]
    public async Task Resolve_HelpOnlyGroups_AreCoveredByAPathThroughThem()
    {
        var model = Model();

        var typeSet = Keys(model.Resolve(Usage("storyteller schema type set")));
        await Assert.That(typeSet).Contains("storyteller schema|Command|schema");
        await Assert.That(typeSet).Contains("storyteller schema type|Command|type");
        await Assert.That(typeSet).Contains("storyteller schema type set|Command|set");
        await Assert.That(typeSet).DoesNotContain("storyteller|Command|storyteller");

        await Assert.That(Keys(model.Resolve(Usage("sform")))).Contains("sform|Command|sform");
        await Assert.That(Keys(model.Resolve(Usage("sform", "--version")))).Contains("sform|Option|--version");
    }

    // -p of BaseContextCommand counts with any [Covers] of a context command; account set's own -p does not.
    [Test]
    public async Task Resolve_ImplicitProjectOption_OnlyOnContextCommands()
    {
        var model = Model();

        await Assert.That(Keys(model.Resolve(Usage("story kv get")))).Contains("storyteller kv get|Option|-p");
        await Assert.That(Keys(model.Resolve(Usage("story kv get")))).DoesNotContain("storyteller kv get|Option|--projectKey");
        await Assert.That(Keys(model.Resolve(Usage("account set")))).DoesNotContain("account set|Option|-p");
        await Assert.That(Keys(model.Resolve(Usage("account set", "-p")))).Contains("account set|Option|-p");
    }

    [Test]
    public async Task Resolve_Values_AnyFormAnyCase_AndProblems()
    {
        var model = Model();

        var value = model.Resolve(Usage("story kv set", "-l=PUBLIC"));
        await Assert.That(value.IsValid).IsTrue();
        await Assert.That(Keys(value)).Contains("storyteller kv set|Value|--protection=public");

        await Assert.That(model.Resolve(Usage("story kv set", "--protection=hyok")).Problems.Single()).Contains("'hyok' is not a value of --protection");
        await Assert.That(model.Resolve(Usage("story kv get", "--view=x")).Problems.Single()).Contains("has no fixed set of values");
        await Assert.That(model.Resolve(Usage("story kv set", "arg2")).Problems.Single()).Contains("takes 2 argument(s)");
        await Assert.That(model.Resolve(Usage("story kv set", "--nope")).Problems.Single()).Contains("has no option --nope");
        await Assert.That(model.Resolve(Usage("story kv nope")).Problems.Single()).Contains("'nope' is no subcommand of 'storyteller kv'");
        await Assert.That(model.Resolve(Usage("story kv set", "create")).Problems).IsEmpty();
    }

    // coverage-exceptions.json against the tests: gated-only items must be listed, and an entry is stale when it names
    // nothing, has no reason, names an unknown feature, is listed twice, is covered by a test that runs everywhere, or names
    // another feature than its tests; an entry whose item no test covers yet is fine.
    [Test]
    public async Task Evaluate_Exceptions_ListedUnlistedAndStale()
    {
        var model = Model();
        var usages = new[]
        {
            Usage("story kv set"),
            Usage("story kv protect"),
            Usage("story kv set", ["--protection=byok"], features: [CliFeatures.Byok]),
            Usage("story kv protect", ["--protection=hsm"], features: [CliFeatures.Hsm]),
            Usage("story kv get", ["arg0"]),
            Usage("story kv set", ["--protection=standard"], features: [CliFeatures.Byok]),
            Usage("story kv set", ["--secret"], skipped: true),
        };
        var exceptions = new CoverageExceptions
        {
            Exceptions =
            [
                Exception("storyteller kv set", "--protection=byok", CliFeatures.Byok),
                Exception("story kv set", "--protection=byok", CliFeatures.Byok),
                Exception("storyteller kv get", "arg0", null),
                Exception("storyteller kv set", "--protection=standard", CliFeatures.Hsm),
                Exception("storyteller kv protect", "--protection=byok", CliFeatures.Byok),
                Exception("storyteller kv protect", "arg0", CliFeatures.Byok) with { Reason = null },
                Exception("storyteller kv", "--prefix", "Bring"),
                Exception("storyteller kv nope", null, null),
            ],
        };

        var report = model.Evaluate(usages, exceptions);

        await Assert.That(report.InvalidCovers).IsEmpty();
        await Assert.That(report.UnlistedExceptions.Select(item => item.Key)).IsEquivalentTo(new[]
        {
            "storyteller kv set|Option|--secret",
            "storyteller kv protect|Value|--protection=hsm",
        });
        var stale = string.Join('\n', report.StaleExceptions);
        await Assert.That(stale).Contains("story kv set --protection=byok: listed twice.");
        await Assert.That(stale).Contains("storyteller kv get arg0: covered by");
        await Assert.That(stale).Contains("storyteller kv set --protection=standard: listed for the feature Hsm");
        await Assert.That(stale).Contains("storyteller kv protect arg0: no reason.");
        await Assert.That(stale).Contains("the feature 'Bring' is none of CliFeatures");
        await Assert.That(stale).Contains("sform has no command 'storyteller kv nope'");
        await Assert.That(stale).DoesNotContain("storyteller kv protect --protection=byok:");
        await Assert.That(report.StaleExceptions.Count).IsEqualTo(6);
        await Assert.That(report.Uncovered.Select(item => item.Key)).Contains("storyteller kv protect|Value|--protection=byok");
    }

    // coverage-values.json against the CLI: an alias path (which For would never find), drift from the enum, unknown or
    // doubled "except" and "refused", "except" without an enum, and an enum-typed option without an entry.
    [Test]
    public async Task CheckValues_ReportsAliasPathsAndDrift()
    {
        var values = new CoverageValues
        {
            Options =
            [
                Values("story kv set", "--protection", ["public", "standard", "hsm", "byok"], refused: ["Hyok"]),
                Values("storyteller kv protect", "--protection", ["standard", "byok"], except: ["Public", "Hyok"]),
                Values("storyteller kv", "--protection", ["public", "standard", "hsm", "byok"], refused: ["Secret"]),
                Values("storyteller config", "--format", ["json"], except: ["Hyok"], enumType: null),
            ],
        };

        var problems = string.Join('\n', new CoverageModel(Tree(), values).CheckValues());

        await Assert.That(problems).Contains("story kv set --protection: write the command's canonical path, \"storyteller kv set\"");
        await Assert.That(problems).Contains("storyteller kv protect --protection: the values differ from the members of Selftest.Level except Public, Hyok: missing Hsm.");
        await Assert.That(problems).Contains("storyteller kv --protection: \"refused\" names Secret");
        await Assert.That(problems).Contains("storyteller kv --protection: the values differ");
        await Assert.That(problems).Contains("storyteller config --format: \"except\", \"refused\" and \"extra\" are members of an enum");
        await Assert.That(problems).Contains("storyteller kv set --mode: its type is the enum Selftest.Mode");

        var both = new CoverageValues { Options = [Values("storyteller kv set", "--protection", ["standard", "hsm", "byok"], except: ["Public"], refused: ["Public", "Hyok"])] };
        await Assert.That(string.Join('\n', new CoverageModel(Tree(), both).CheckValues())).Contains("Public in both \"except\"");

        await Assert.That(Model().CheckValues()).IsEmpty();
    }

    // A positional argument with a fixed set ("argument": "arg0"): each value is an item "arg0=value", in any case, listed in
    // the catalogue as written there; an entry names exactly one option or argument the command has, once, and an enum it
    // names is checked like an option's.
    [Test]
    public async Task ArgumentValues_ResolveCheckAndCompare()
    {
        var model = new CoverageModel(Tree(), new CoverageValues
        {
            Options =
            [
                ArgumentValues("storyteller kv get", "arg0", ["public", "standard"], enumType: null),
                ArgumentValues("storyteller kv protect", "arg0", ["public", "standard", "hsm", "byok"], refused: ["Hyok"]),
                Values("storyteller kv set", "--mode", ["merge", "replace"], enumType: null),
            ],
        });

        await Assert.That(model.CheckValues()).IsEmpty();
        await Assert.That(model.Items.Select(item => item.Key)).Contains("storyteller kv get|Value|arg0=public");
        await Assert.That(model.Items.Select(item => item.Key)).Contains("storyteller kv protect|Value|arg0=byok");

        var value = model.Resolve(Usage("story kv get", "arg0", "arg0=STANDARD"));
        await Assert.That(value.IsValid).IsTrue();
        await Assert.That(Keys(value)).Contains("storyteller kv get|Value|arg0=standard");
        await Assert.That(model.Resolve(Usage("story kv get", "arg0=hsm")).Problems.Single()).Contains("'hsm' is not a value of arg0 of 'storyteller kv get'");
        await Assert.That(model.Resolve(Usage("story kv set", "arg0=x")).Problems.Single()).Contains("arg0 of 'storyteller kv set' has no fixed set of values");
        await Assert.That(model.Resolve(Usage("story kv get", "arg1=x")).Problems.Single()).Contains("takes 1 argument(s)");

        await Assert.That(CatalogueCovers.IsItem("arg0=public")).IsTrue();
        await Assert.That(CatalogueCovers.Compare(Row("get", "arg0", "arg0=standard"), Resolve(model, Usage("story kv get", "arg0", "arg0=Standard")))).IsEmpty();
        var missing = CatalogueCovers.Compare(Row("get", "arg0", "arg0=public"), Resolve(model, Usage("story kv get", "arg0")));
        await Assert.That(missing.Single()).Contains("the row lists `arg0=public`, no [Covers] does.");

        var wrong = new CoverageValues
        {
            Options =
            [
                ArgumentValues("storyteller kv get", "arg1", ["a"], enumType: null),
                ArgumentValues("storyteller kv protect", "arg0", ["public", "standard"]),
                ArgumentValues("storyteller kv set", "arg0", ["a"], enumType: null) with { Option = "--secret" },
                ArgumentValues("storyteller kv set", "arg1", ["a"], enumType: null),
                ArgumentValues("storyteller kv set", "arg1", ["b"], enumType: null),
            ],
        };
        var problems = string.Join('\n', new CoverageModel(Tree(), wrong).CheckValues());
        await Assert.That(problems).Contains("storyteller kv get arg1: 'storyteller kv get' has no argument arg1 (its arguments: arg0 (Key)).");
        await Assert.That(problems).Contains("storyteller kv protect arg0: the values differ from the members of Selftest.Level: missing Hsm, Byok, Hyok.");
        await Assert.That(problems).Contains("name either an \"option\" or an \"argument\"");
        await Assert.That(problems).Contains("storyteller kv set arg1: the argument is listed twice.");
    }

    // A misspelled field fails the load with the file's name and the field, "$comment" is welcome at both levels.
    [Test]
    public async Task Load_UnknownField_Fails_CommentsAllowed()
    {
        using var sandbox = new SelfTestSandbox();
        var fileSystem = sandbox.FileSystem;
        var good = fileSystem.Path.Combine(sandbox.WorkingDirectory, "good.json");
        fileSystem.File.WriteAllText(good, """{ "$comment": "x", "exceptions": [ { "$comment": "y", "command": "storyteller kv set", "item": "--protection=byok", "feature": "Byok", "reason": "z" } ] }""", new UTF8Encoding(false));
        var typo = fileSystem.Path.Combine(sandbox.WorkingDirectory, "typo.json");
        fileSystem.File.WriteAllText(typo, """{ "exceptions": [ { "command": "storyteller kv set", "item": "--protection=byok", "feture": "Byok", "reason": "z" } ] }""", new UTF8Encoding(false));
        var values = fileSystem.Path.Combine(sandbox.WorkingDirectory, "values.json");
        fileSystem.File.WriteAllText(values, """{ "options": [ { "command": "storyteller kv set", "option": "--protection", "values": [ "public" ], "source": "s", "excpet": [ "Hyok" ] } ] }""", new UTF8Encoding(false));

        await Assert.That(CoverageExceptions.Load(good, fileSystem).Exceptions.Single().Feature).IsEqualTo("Byok");
        var exception = await Assert.That(() => CoverageExceptions.Load(typo, fileSystem)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("feture");
        await Assert.That(exception.Message).Contains(CoverageExceptions.FileName);
        var valuesException = await Assert.That(() => CoverageValues.Load(values, fileSystem)).Throws<InvalidOperationException>();
        await Assert.That(valuesException!.Message).Contains("excpet");
    }

    // A context case lists --projectKey, -v and --view once and covers them on every command it runs.
    [Test]
    public async Task CatalogueCovers_ContextRow_OneTokenOnManyCommands()
    {
        var model = Model();
        var row = Row("--projectKey", "-v", "--view");

        var differences = CatalogueCovers.Compare(row, Resolve(
            model,
            Usage("story kv set", "--projectKey", "-v", "--view"),
            Usage("story kv get", "--projectKey", "-v", "--view"),
            Usage("story kv protect", "--projectKey", "--view"),
            Usage("story config", "--projectKey", "-v")));

        await Assert.That(differences).IsEmpty();
    }

    // KV-POL-07: --protection and --protection=byok once in the row, on kv set and kv protect in the steps.
    [Test]
    public async Task CatalogueCovers_ValueListedOnce_CoveredOnSeveralCommands()
    {
        var differences = CatalogueCovers.Compare(
            Row("--protection", "--protection=byok"),
            Resolve(Model(), Usage("story kv set", "--protection", "--protection=byok"), Usage("story kv protect", "--protection", "--protection=byok")));

        await Assert.That(differences).IsEmpty();
    }

    // A token the row lists twice (arg0 of set and of get) needs two commands; two paths to one command are one.
    [Test]
    public async Task CatalogueCovers_TokenListedTwice_NeedsTwoCommands()
    {
        var model = Model();
        var row = Row("set", "arg0", "get", "arg0");

        await Assert.That(CatalogueCovers.Compare(row, Resolve(model, Usage("story kv set", "arg0"), Usage("story kv get", "arg0")))).IsEmpty();

        var short1 = CatalogueCovers.Compare(row, Resolve(model, Usage("story kv set", "arg0"), Usage("story kv get")));
        await Assert.That(short1.Single()).Contains("the row lists `arg0` 2 times (once per command that uses it), the [Covers] of 1 command(s) list it.");

        var oneCommand = CatalogueCovers.Compare(
            Row("config", "configuration", "arg0", "arg0"),
            Resolve(model, Usage("story config", "arg0"), Usage("story configuration", "arg0")));
        await Assert.That(oneCommand.Single()).Contains("the row lists `arg0` 2 times");
        await Assert.That(CatalogueCovers.Compare(Row("config", "configuration", "arg0"), Resolve(model, Usage("story config", "arg0"), Usage("story configuration", "arg0")))).IsEmpty();
    }

    [Test]
    public async Task CatalogueCovers_Mismatches()
    {
        var model = Model();

        var extra = CatalogueCovers.Compare(Row("set", "arg0"), Resolve(model, Usage("story kv set", "arg0", "--secret")));
        await Assert.That(extra.Single()).Contains("[Covers] list `--secret`, the row does not.");

        var missing = CatalogueCovers.Compare(Row("set", "arg0", "-s"), Resolve(model, Usage("story kv set", "arg0")));
        await Assert.That(missing.Single()).Contains("the row lists `-s`, no [Covers] does.");

        var claim = CatalogueCovers.Compare(Row("set"), Resolve(model, Usage("story kv set"), Usage("story kv get")));
        await Assert.That(claim.Single()).Contains("covers `get`, which the row does not list.");

        var command = CatalogueCovers.Compare(Row("create", "arg0"), Resolve(model, Usage("story kv set", "arg0")));
        await Assert.That(command.Single()).Contains("the row lists `create`, which no [Covers] covers");

        var helpOnly = CatalogueCovers.Compare(Row("schema", "type", "set", "arg0"), Resolve(model, Usage("story schema type set", "arg0")));
        await Assert.That(helpOnly).IsEmpty();

        // A value compares as the catalogue writes it (long form, the value of coverage-values.json); a form does not.
        var value = CatalogueCovers.Compare(Row("--protection", "--protection=public"), Resolve(model, Usage("story kv set", "--protection", "-l=PUBLIC")));
        await Assert.That(value).IsEmpty();
        var form = CatalogueCovers.Compare(Row("--protection"), Resolve(model, Usage("story kv set", "-l")));
        await Assert.That(form.Count).IsEqualTo(2);

        var invalid = CatalogueCovers.Compare(Row("set"), Resolve(model, Usage("story kv set", "--nope")));
        await Assert.That(string.Join('\n', invalid)).Contains("has no option --nope");

        await Assert.That(CatalogueCovers.Compare(Row("set"), []).Single()).Contains("[Covers] is missing");
    }

    // The Test cell: "<Method>" and "<Method>(<variant>)" of the heading's class, "<Class>.<Method>(<variant>)" of another
    // class; a named class without a variant, another form and a variant that is no $name are problems of the catalogue.
    [Test]
    public async Task Catalogue_TestCell_FormsAndProblems()
    {
        var catalogue = Catalogue.Parse(string.Join('\n', new[]
        {
            "| [Self](#self) | `Tests/Self` | 3 |",
            "## Self",
            "### Plain (`SelfTests`)",
            "| SLF-TST-01 | 1 | plain | Medium | Any | | `set` | `Plain_Test` |",
            "| SLF-TST-02 | 2 | a variant | Medium | Any | | `set` | `Plain_Test(one)` |",
            "| SLF-TST-03 | 3 | a variant of another class | Medium | Owner | P | `get` | `OtherTests.Shared_Test(two-words)` |",
            "| SLF-TST-04 | 4 | a class without a variant | Medium | Any | | `set` | `OtherTests.Shared_Test` |",
            "| SLF-TST-05 | 5 | another form | Medium | Any | | `set` | `Plain Test` |",
            "| SLF-TST-06 | 6 | no $name | Medium | Any | | `set` | `Plain_Test(Bad_Name)` |",
            $"| SLF-TST-07 | 7 | a long $name | Medium | Any | | `set` | `Plain_Test({new string('a', 41)})` |",
        }));

        await Assert.That(catalogue.Cases.Select(row => $"{row.Reference} {row.ClassName}.{row.Method} {row.Variant ?? "-"} {row.Test}")).IsEquivalentTo(new[]
        {
            "SLF-TST-01 SelfTests.Plain_Test - Tests/Self/SelfTests.Plain_Test",
            "SLF-TST-02 SelfTests.Plain_Test one Tests/Self/SelfTests.Plain_Test(one)",
            "SLF-TST-03 OtherTests.Shared_Test two-words Tests/Self/OtherTests.Shared_Test(two-words)",
        });
        var other = catalogue.Cases[2];
        await Assert.That(other.ClassFullName).IsEqualTo($"{CatalogueTests.TestsNamespace}.Self.OtherTests");
        await Assert.That(other.SubFolder).IsEqualTo("Plain");
        await Assert.That(other.Name).IsEqualTo("Shared_Test(two-words)");

        var problems = string.Join('\n', catalogue.Problems);
        await Assert.That(catalogue.Problems.Count).IsEqualTo(4);
        await Assert.That(problems).Contains("SLF-TST-04: the Test cell `OtherTests.Shared_Test` names the class OtherTests without a variant");
        await Assert.That(problems).Contains("SLF-TST-05: the Test cell `Plain Test` is none of `<Method>`, `<Method>(<variant>)` and `<Class>.<Method>(<variant>)`.");
        await Assert.That(problems).Contains("SLF-TST-06: the variant `Bad_Name` of the Test cell `Plain_Test(Bad_Name)` is no $name");
        await Assert.That(problems).Contains("SLF-TST-07: the variant `aaaa");

        // A variant row asks for [MethodDataSource] and no [TestCase]: its variant links the case with $case.
        await Assert.That(string.Join(' ', CatalogueTests.ExpectedAttributes(other))).IsEqualTo("[Test] [MethodDataSource(…)] [UserRole(Role.Owner)] [DisposableProject]");
        await Assert.That(string.Join(' ', CatalogueTests.ExpectedAttributes(catalogue.Cases[0]))).IsEqualTo("[Test] [TestCase(1)] [UserRole(Role.Any)]");
    }

    // A variant row: its $case is the row's Testiny id and the method has no [TestCase], the method takes its variants
    // through [MethodDataSource] and its model as its only parameter, and the variant binds to that parameter's type.
    [Test]
    public async Task CatalogueVariants_CaseAndModel()
    {
        var variants = Variants("""
            {
              "WithModel": [
                { "$name": "good", "$case": 7, "kind": "one" },
                { "$name": "wrong-case", "$case": 8, "kind": "two" },
                { "$name": "no-case", "kind": "one" },
                { "$name": "misspelled", "$case": 7, "kind": "tow" },
                { "$name": "unknown", "$case": 7, "kind": "one", "count": 1 },
              ],
            }
            """);
        var row = VariantRow("7", "good");
        var withModel = Sample(nameof(WithModel));

        await Assert.That(CatalogueVariants.Compare(row, variants["good"], withModel, [])).IsEmpty();
        await Assert.That(CatalogueVariants.Compare(row, variants["good"], withModel, ["7"]).Single()).IsEqualTo("[TestCase] links 7; a method with variants has no [TestCase], each variant links its own case with \"$case\".");
        await Assert.That(CatalogueVariants.Compare(row, variants["wrong-case"], withModel, []).Single()).IsEqualTo("$case is 8, the row's Testiny id is 7.");
        await Assert.That(CatalogueVariants.Compare(row, variants["no-case"], withModel, []).Single()).IsEqualTo("$case is missing; the variant \"no-case\" of WithModel in Sample.json needs \"$case\": 7.");

        var misspelled = CatalogueVariants.Compare(row, variants["misspelled"], withModel, []).Single();
        await Assert.That(misspelled).StartsWith("model: Sample.json: WithModel[3] (misspelled): $.kind: The JSON value could not be converted to ");
        await Assert.That(misspelled).DoesNotContain("LineNumber");
        await Assert.That(CatalogueVariants.Compare(row, variants["unknown"], withModel, []).Single()).StartsWith("model: Sample.json: WithModel[4] (unknown): $.count: ");

        await Assert.That(CatalogueVariants.Compare(row, variants["good"], Sample(nameof(WithoutSource)), []).Single()).IsEqualTo("[MethodDataSource] is missing; a method with variants takes them from JsonModels.Read.");
        await Assert.That(CatalogueVariants.Compare(row, variants["good"], Sample(nameof(WithoutModel)), [])).IsEquivalentTo(new[]
        {
            "[MethodDataSource] is missing; a method with variants takes them from JsonModels.Read.",
            "model: WithoutModel takes 0 parameters; a method with variants takes its model as its only parameter.",
        });
    }

    // A variant row without a Testiny id (its case only in its case file) links its case by the reference.
    [Test]
    public async Task CatalogueVariants_ACaseOnlyInItsFile_IsLinkedByItsReference()
    {
        var variants = Variants("""
            {
              "WithModel": [
                { "$name": "by-reference", "$case": "SLF-TST-7", "kind": "one" },
                { "$name": "by-number", "$case": 7, "kind": "one" },
                { "$name": "no-case", "kind": "one" },
              ],
            }
            """);
        var row = VariantRow("7", "by-reference") with { Testiny = string.Empty };
        var withModel = Sample(nameof(WithModel));

        await Assert.That(CatalogueVariants.Compare(row, variants["by-reference"], withModel, [])).IsEmpty();
        await Assert.That(CatalogueVariants.Compare(row, variants["by-number"], withModel, []).Single()).IsEqualTo("$case is 7, the row's reference is SLF-TST-7.");
        await Assert.That(CatalogueVariants.Compare(row, variants["no-case"], withModel, []).Single()).IsEqualTo("$case is missing; the variant \"no-case\" of WithModel in Sample.json needs \"$case\": \"SLF-TST-7\".");
    }

    // No label of a variant is a category the CLI suite acts on (CliCategories, Requires-<feature>, Machine-<name>), in
    // any case; other labels are fine.
    [Test]
    public async Task CatalogueVariants_Labels_NoCategoryOfTheSuite()
    {
        var variants = Variants("""
            { "WithModel": [ { "$name": "labelled", "$case": 7, "$labels": [ "smoke", "terminal", "Requires-Byok", "machine-apikey", "DisposableProject", "Machines" ], "kind": "one" } ] }
            """);

        var differences = CatalogueVariants.Compare(VariantRow("7", "labelled"), variants["labelled"], Sample(nameof(WithModel)), []);

        await Assert.That(differences.Select(difference => difference[..difference.IndexOf(" is a category", StringComparison.Ordinal)])).IsEquivalentTo(new[]
        {
            "$labels: \"terminal\"",
            "$labels: \"Requires-Byok\"",
            "$labels: \"machine-apikey\"",
            "$labels: \"DisposableProject\"",
        });
        await Assert.That(differences[0]).Contains("Requires-…").And.Contains("Machine-…").And.Contains("which CliTest acts on; the method's attributes give it to all its variants.");
        await Assert.That(CatalogueVariants.IsSuiteCategory(CliCategories.MachineOnly)).IsTrue();
        await Assert.That(CatalogueVariants.IsSuiteCategory("certificatekinds")).IsTrue();
        await Assert.That(CatalogueVariants.IsSuiteCategory("smoke")).IsFalse();
        await Assert.That(CatalogueVariants.IsSuiteCategory("Machines")).IsFalse();
    }

    // The method's [Covers] cover its variants together, so they are compared with the Covers of all its variant rows as
    // one row: each row alone differs, the three as one do not, and a token no [Covers] lists still shows.
    [Test]
    public async Task CatalogueVariants_OneRow_TheCoversOfAMethodsRows()
    {
        var model = Model();
        var resolved = Resolve(model, Usage("story kv set", "arg0", "-s"), Usage("story kv get", "arg0"), Usage("story kv protect", "arg0", "--protection"));
        var set = VariantRow("1", "set", 30, "set", "arg0", "-s");
        var get = VariantRow("2", "get", 10, "get", "arg0");
        var protect = VariantRow("3", "protect", 20, "protect", "arg0", "--protection");

        await Assert.That(CatalogueCovers.Compare(set, resolved)).IsNotEmpty();
        var one = CatalogueVariants.OneRow([set, get, protect]);
        await Assert.That(one.Reference).IsEqualTo(get.Reference);
        await Assert.That(string.Join(", ", one.Covers)).IsEqualTo("get, arg0, protect, arg0, --protection, set, arg0, -s");
        await Assert.That(CatalogueCovers.Compare(one, resolved)).IsEmpty();

        var more = CatalogueVariants.OneRow([set, get with { Covers = ["get", "arg0", "arg0"] }, protect]);
        await Assert.That(CatalogueCovers.Compare(more, resolved).Single()).Contains("the row lists `arg0` 4 times (once per command that uses it), the [Covers] of 3 command(s) list it.");
    }

    // A method whose every variant has $skip is gated like a [Skip] method; one variant that runs, or no variants, is not.
    [Test]
    public async Task CatalogueVariants_EveryVariantSkipped_IsGated()
    {
        const string json = """
            {
              "All": [ { "$name": "a", "$skip": "not yet" }, { "$name": "b", "$skip": "not yet" } ],
              "Some": [ { "$name": "a", "$skip": "not yet" }, { "$name": "b" } ],
            }
            """;
        var file = ScenarioModels.Parse(json, "Sample.json");

        await Assert.That(CatalogueVariants.AreAllSkipped(file, "All")).IsTrue();
        await Assert.That(CatalogueVariants.AreAllSkipped(file, "Some")).IsFalse();
        await Assert.That(CatalogueVariants.AreAllSkipped(file, "None")).IsFalse();
        await Assert.That(CatalogueVariants.AreAllSkipped(null, "All")).IsFalse();
        await Assert.That(CatalogueVariants.AreAllSkipped(file, "Some", "a")).IsTrue();
        await Assert.That(CatalogueVariants.AreAllSkipped(file, "Some", "b")).IsFalse();
        await Assert.That(CatalogueVariants.AreAllSkipped(file, "Some", "c")).IsFalse();

        var usage = new CoversUsage(typeof(CoverageRulesSelfTests), AnyTest, new CoversAttribute("story kv set", "--secret"), IsTest: true, [], CatalogueVariants.AreAllSkipped(file, "All"));
        var report = Model().Evaluate([Usage("story kv set"), usage], new CoverageExceptions { Exceptions = [] });
        await Assert.That(report.UnlistedExceptions.Select(item => item.Key)).Contains("storyteller kv set|Option|--secret");
    }

    // A [Covers] of a variant that the models do not have is a problem of the coverage, not a cover that always runs.
    [Test]
    public async Task CoversUsage_WithAVariantThatDoesNotExist_IsInvalid()
    {
        var file = ScenarioModels.Parse("""{ "Some": [ { "$name": "a" }, { "$name": "b" } ] }""", "Sample.json");

        await Assert.That(CatalogueVariants.VariantProblem(file, "Some", null)).IsNull();
        await Assert.That(CatalogueVariants.VariantProblem(file, "Some", "b")).IsNull();
        await Assert.That(CatalogueVariants.VariantProblem(null, "Some", "a")).IsEqualTo("'a' is no variant of Some (it has none).");

        var problem = CatalogueVariants.VariantProblem(file, "Some", "c");
        await Assert.That(problem).IsEqualTo("'c' is no variant of Some (it has a, b).");

        var usage = new CoversUsage(typeof(CoverageRulesSelfTests), AnyTest, new CoversAttribute("story kv set", "--secret") { Variant = "c" }, IsTest: true, [], IsSkipped: false, problem);
        await Assert.That(usage.Written).IsEqualTo("[Covers(\"story kv set\", \"--secret\", Variant = \"c\")]");
        await Assert.That(Model().Evaluate([usage], new CoverageExceptions { Exceptions = [] }).InvalidCovers.Single()).EndsWith("'c' is no variant of Some (it has a, b).");
    }

    // CoversUsage.Read reads the models of each class: the pilot's Schema_Restore with its embedded models runs, so its
    // three [Covers] are not gated; given models of the same class whose variants all have $skip, the three are gated, and
    // with one variant skipped only the [Covers] of that variant is.
    [Test]
    public async Task CoversUsage_Read_GatesTheCoversOfSkippedVariants()
    {
        const string allSkippedJson = """
            { "Schema_Restore": [ { "$name": "type", "$skip": "not yet", "kind": "type" }, { "$name": "annotation", "$skip": "not yet", "kind": "annotation" }, { "$name": "descendant", "$skip": "not yet", "kind": "descendant" } ] }
            """;
        const string oneSkippedJson = """
            { "Schema_Restore": [ { "$name": "type", "$skip": "not yet", "kind": "type" }, { "$name": "annotation", "kind": "annotation" }, { "$name": "descendant", "kind": "descendant" } ] }
            """;
        var assembly = typeof(CoverageRulesSelfTests).Assembly;
        var restore = typeof(SchemaRestoreTests).GetMethod(nameof(SchemaRestoreTests.Schema_Restore))!;
        var allSkipped = ScenarioModels.Parse(allSkippedJson, "SchemaRestoreTests.json");
        var oneSkipped = ScenarioModels.Parse(oneSkippedJson, "SchemaRestoreTests.json");

        var embedded = CoversUsage.ModelsOf(typeof(SchemaRestoreTests));
        await Assert.That(embedded?.Source).IsEqualTo("SchemaRestoreTests.json");
        await Assert.That(embedded!.VariantsOf(restore.Name).Count).IsEqualTo(3);

        await Assert.That(Gated(CoversUsage.Read(assembly))).IsEqualTo(string.Empty);
        await Assert.That(Gated(CoversUsage.Read(assembly, type => type == typeof(SchemaRestoreTests) ? allSkipped : CoversUsage.ModelsOf(type)))).IsEqualTo("annotation, descendant, type");
        await Assert.That(Gated(CoversUsage.Read(assembly, type => type == typeof(SchemaRestoreTests) ? oneSkipped : CoversUsage.ModelsOf(type)))).IsEqualTo("type");

        string Gated(IReadOnlyList<CoversUsage> usages)
        {
            return string.Join(", ", usages.Where(usage => usage.Method == restore && usage.IsSkipped && usage.IsGated).Select(usage => usage.Covers.Variant).Order(StringComparer.Ordinal));
        }
    }

    // sform
    //   storyteller (story)             context, arg0
    //     config (configuration)        context, -f|--format, arg0
    //     kv (key-values)               context, --protection, --prefix
    //       set (create)                context, -l|--protection, -s|--secret, --mode (an enum), arg0, arg1
    //       get                         context, arg0
    //       protect                     context, --protection, arg0
    //     schema                        help only, context
    //       type                        help only, context
    //         set                       context, arg0
    //   account (access, login)         -o|--organization
    //     set                           its own -p|--project
    private static CommandTree Tree()
    {
        var root = new CliCommand(CliCommand.RootName, [], "Selftest.PlatformCommand", null) { IsHelpOnly = true, Options = [Option("Selftest.PlatformCommand", "--version")] };
        var story = new CliCommand("storyteller", ["story"], "Selftest.StorytellerCommand", root) { Options = Context(), Arguments = [Argument(0, "Key")] };
        _ = new CliCommand("config", ["configuration"], "Selftest.ConfigCommand", story) { Options = [.. Context(), Option("Selftest.ConfigCommand", "-f", "--format")], Arguments = [Argument(0, "Key")] };
        var kv = new CliCommand("kv", ["key-values"], "Selftest.KvCommand", story) { Options = [.. Context(), Option("Selftest.KvCommand", "--protection"), Option("Selftest.KvCommand", "--prefix")] };
        _ = new CliCommand("set", ["create"], "Selftest.KvSetCommand", kv)
        {
            Options = [.. Context(), Option("Selftest.KvSetCommand", "-l", "--protection"), Option("Selftest.KvSetCommand", "-s", "--secret"), new CliOption(["--mode"], "Selftest.KvSetCommand", "Mode", Mode, Mode, ["Merge", "Replace"])],
            Arguments = [Argument(0, "Key"), Argument(1, "Value")],
        };
        _ = new CliCommand("get", [], "Selftest.KvGetCommand", kv) { Options = Context(), Arguments = [Argument(0, "Key")] };
        _ = new CliCommand("protect", [], "Selftest.KvProtectCommand", kv) { Options = [.. Context(), Option("Selftest.KvProtectCommand", "--protection")], Arguments = [Argument(0, "Key")] };
        var schema = new CliCommand("schema", [], "Selftest.SchemaCommand", story) { IsHelpOnly = true, Options = Context() };
        var type = new CliCommand("type", [], "Selftest.SchemaTypeCommand", schema) { IsHelpOnly = true, Options = Context() };
        _ = new CliCommand("set", [], "Selftest.SchemaTypeSetCommand", type) { Options = Context(), Arguments = [Argument(0, "Key")] };
        var account = new CliCommand("account", ["access", "login"], "Selftest.AccountCommand", root) { Options = [Option("Selftest.AccountCommand", "-o", "--organization")] };
        _ = new CliCommand("set", [], "Selftest.AccountSetCommand", account) { Options = [Option("Selftest.AccountSetCommand", "-p", "--project")] };

        return new CommandTree(root, "selftest.dll", new Dictionary<string, IReadOnlyList<string>?>(StringComparer.Ordinal)
        {
            [Level] = ["Public", "Standard", "Hsm", "Byok", "Hyok"],
        });
    }

    private static CoverageModel Model()
    {
        return new CoverageModel(Tree(), new CoverageValues
        {
            Options =
            [
                Values("storyteller kv set", "--protection", ["public", "standard", "hsm", "byok"], refused: ["Hyok"]),
                Values("storyteller kv protect", "--protection", ["standard", "hsm", "byok"], except: ["Public", "Hyok"]),
                Values("storyteller kv set", "--mode", ["merge", "replace"], enumType: null),
            ],
        });
    }

    private static IReadOnlyList<CliOption> Context()
    {
        return [Option(CommandTree.ContextCommandType, "-p", "--projectKey"), Option(CommandTree.ContextCommandType, "-v", "--view")];
    }

    private static CliOption Option(string declaringType, params string[] forms)
    {
        return new CliOption(forms, declaringType, "Member", "string?", null, null);
    }

    private static CliArgument Argument(int index, string name)
    {
        return new CliArgument(index, name, "Selftest.Command", name);
    }

    private static CoverageValues.Entry Values(string command, string option, string[] values, string[]? except = null, string[]? refused = null, string? enumType = Level)
    {
        return new CoverageValues.Entry { Command = command, Option = option, Values = values, Enum = enumType, Except = except ?? [], Refused = refused ?? [], Source = "selftest" };
    }

    private static CoverageValues.Entry ArgumentValues(string command, string argument, string[] values, string[]? refused = null, string? enumType = Level)
    {
        return new CoverageValues.Entry { Command = command, Argument = argument, Values = values, Enum = enumType, Refused = refused ?? [], Source = "selftest" };
    }

    private static CoverageExceptions.Entry Exception(string command, string? item, string? feature)
    {
        return new CoverageExceptions.Entry { Command = command, Item = item, Feature = feature, Reason = "selftest" };
    }

    private static CoversUsage Usage(string command, params string[] items)
    {
        return Usage(command, items, features: [], skipped: false);
    }

    private static CoversUsage Usage(string command, string[] items, string[]? features = null, bool skipped = false)
    {
        return new CoversUsage(typeof(CoverageRulesSelfTests), AnyTest, new CoversAttribute(command, items), IsTest: true, features ?? [], skipped);
    }

    private static List<ResolvedCovers> Resolve(CoverageModel model, params CoversUsage[] usages)
    {
        return [.. usages.Select(model.Resolve)];
    }

    private static string[] Keys(ResolvedCovers resolved)
    {
        return [.. resolved.Items.Select(item => item.Key)];
    }

    private static CatalogueCase Row(params string[] covers)
    {
        return new CatalogueCase
        {
            Reference = "SLF-TST-01",
            Testiny = "1",
            Title = "A self test row",
            Priority = "Medium",
            Role = "Any",
            Modes = [],
            Covers = covers,
            Method = "Selftest",
            Section = new CatalogueSection("Self", "Tests/Self", 1),
            SubFolder = "Self",
            ClassName = "SelfTests",
            Line = 1,
        };
    }

    private static CatalogueCase VariantRow(string testiny, string variant, int line = 1, params string[] covers)
    {
        return Row(covers) with { Reference = $"SLF-TST-{testiny}", Testiny = testiny, Method = nameof(WithModel), Variant = variant, Line = line };
    }

    private static Dictionary<string, ScenarioVariant> Variants(string json)
    {
        return ScenarioModels.Parse(json, "Sample.json").VariantsOf(nameof(WithModel)).ToDictionary(variant => variant.Name, StringComparer.Ordinal);
    }

    private static MethodInfo Sample(string name)
    {
        return typeof(CoverageRulesSelfTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
    }

    // The shapes of a method with variants for CatalogueVariants.Compare; never run (no [Test]).
    [MethodDataSource(nameof(NoModels))]
    private static void WithModel(SampleModel model)
    {
        _ = model;
    }

    private static void WithoutSource(SampleModel model)
    {
        _ = model;
    }

    private static void WithoutModel()
    {
    }

    private static IEnumerable<SampleModel> NoModels()
    {
        return [];
    }

    // The model of the sample variants: "kind" only.
    private sealed record SampleModel(SampleKind Kind);
}
