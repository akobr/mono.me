using System.Reflection;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The JSON models of the admin UI tests against the tests that read them (ScenarioModelsCheck): the check over the
// assembly, and each rule on models in memory. The fixture of the rules is a test of this class, Fixture_TakesItsModel,
// whose data source returns one row written in code; the shapes TUnit must not run are methods without [Test] of Shapes.
// Plain TUnit tests, no target.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class ScenarioModelsTests
{
    private const string Source = "ScenarioModelsTests.json";

    private static readonly IReadOnlySet<string> NoVariants = new HashSet<string>();

    public enum FixtureKind
    {
        One,
        Two,
    }

    // The one row of the fixture, written in code.
    public static IEnumerable<TestDataRow<FixtureModel>> FixtureRows()
    {
        return [new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.One, 1))];
    }

    // Every model file of the assembly: <Class>.json of the test classes in Tests/.
    [Test]
    public async Task TheModelsOfTheAssembly_MatchTheirTests()
    {
        var problems = ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests).Assembly);

        await Assert.That(problems).IsEmpty().Because(
            $"every model file of the admin UI suite belongs to a class, parses, names public [Test] methods with [MethodDataSource] that take their model as their only parameter, binds to it and labels no category of the suite, and every data source of TestDataRow<…> returns its rows:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
    }

    // Every test of a case takes its data from its model, or says with [NoInputModel] what it does instead; the exceptions
    // are listed in docs/Platform/UI.Admin.AutomationTests/test-cases.md.
    [Test]
    public async Task EveryTestOfACase_HasAModelOrSaysWhyNot()
    {
        var tests = ScenarioModelsCheck.UnmodelledTests(typeof(ScenarioModelsTests).Assembly);

        await Assert.That(tests).IsEmpty().Because(
            $"every test of a case has an input model in <Class>.json, or [NoInputModel] with its reason:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", tests)}");
    }

    // The fixture of the rules: a test with [MethodDataSource] that takes its model as its only parameter.
    [Test]
    [MethodDataSource(nameof(FixtureRows))]
    public async Task Fixture_TakesItsModel(FixtureModel model)
    {
        await Assert.That(model).IsEqualTo(new FixtureModel(FixtureKind.One, 1));
    }

    // A test that TUnit runs with a token beside its model, which a test with JSON models does not take.
    [Test]
    [MethodDataSource(nameof(FixtureRows))]
    public async Task Fixture_WithAToken(FixtureModel model, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        await Assert.That(model.Kind).IsEqualTo(FixtureKind.One);
    }

    // A test that TUnit runs with the rows of two data sources, while JSON models are read by one.
    [Test]
    [MethodDataSource(nameof(FixtureRows))]
    [MethodDataSource(nameof(FixtureRows))]
    public async Task Fixture_WithTwoSources(FixtureModel model)
    {
        await Assert.That(model.Kind).IsEqualTo(FixtureKind.One);
    }

    [Test]
    public async Task Models_OfTheFixture_HaveNoProblem()
    {
        var models = Parse("""
            {
              // The variants of the fixture, with a comment and a trailing comma as a model file may have.
              "Fixture_TakesItsModel": [
                { "$name": "one", "$case": 12, "$labels": [ "smoke" ], "kind": "one", "count": 1 },
                { "$name": "two", "$skip": "not yet", "kind": "two", "count": 2 },
              ],
            }
            """);

        await Assert.That(ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models)).IsEmpty();
    }

    // A key names a public [Test] method of the class with [MethodDataSource]: not a method that does not exist, not a
    // data source, not a test without one.
    [Test]
    public async Task AKey_IsAPublicTestMethodWithADataSource()
    {
        var models = Parse($$"""
            {
              "Missing": [ { "$name": "a" } ],
              "{{nameof(FixtureRows)}}": [ { "$name": "a" } ],
              "{{nameof(Models_OfTheFixture_HaveNoProblem)}}": [ { "$name": "a" } ],
            }
            """);

        await Assert.That(ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models)).IsEquivalentTo(new[]
        {
            $"{Source}: Missing is not a public [Test] method of {typeof(ScenarioModelsTests).FullName}.",
            $"{Source}: FixtureRows is not a public [Test] method of {typeof(ScenarioModelsTests).FullName}.",
            $"{Source}: Models_OfTheFixture_HaveNoProblem has no [MethodDataSource]; a test with JSON models takes its variants from JsonModels.Read.",
            $"{Source}: Models_OfTheFixture_HaveNoProblem takes 0 parameters; a test with JSON models takes its model as its only parameter.",
        });
    }

    [Test]
    public async Task AMethod_TakesItsModelAsItsOnlyParameter()
    {
        var models = Parse("""{ "Fixture_WithAToken": [ { "$name": "one", "kind": "one", "count": 1 } ] }""");

        await Assert.That(ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models).Single())
            .IsEqualTo($"{Source}: Fixture_WithAToken takes 2 parameters; a test with JSON models takes its model as its only parameter.");
    }

    [Test]
    public async Task AMethod_TakesItsVariantsFromOneDataSource()
    {
        var models = Parse("""{ "Fixture_WithTwoSources": [ { "$name": "one", "kind": "one", "count": 1 } ] }""");

        await Assert.That(ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models).Single())
            .IsEqualTo($"{Source}: Fixture_WithTwoSources has 2 data sources ([MethodDataSource], [MethodDataSource]); a test with JSON models takes its variants from JsonModels.Read only.");
    }

    // Each variant binds to the method's parameter, with the problems of ScenarioVariant.Bind.
    [Test]
    public async Task AVariant_BindsToTheParameter()
    {
        var models = Parse("""
            {
              "Fixture_TakesItsModel": [
                { "$name": "good", "kind": "one", "count": 1 },
                { "$name": "misspelled", "kind": "onee", "count": 1 },
                { "$name": "unknown", "kind": "one", "count": 1, "colour": "red" },
                { "$name": "missing", "kind": "one" },
              ],
            }
            """);

        var problems = ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models);

        await Assert.That(problems.Count).IsEqualTo(3);
        await Assert.That(problems[0]).StartsWith($"{Source}: Fixture_TakesItsModel[1] (misspelled): $.kind: ");
        await Assert.That(problems[1]).StartsWith($"{Source}: Fixture_TakesItsModel[2] (unknown): $");
        await Assert.That(problems[1]).Contains("colour");
        await Assert.That(problems[2]).StartsWith($"{Source}: Fixture_TakesItsModel[3] (missing): ");
    }

    // A label that is a category the suite acts on (PlatformCategories), in any case; other labels are fine.
    [Test]
    public async Task ALabel_IsNoCategoryOfTheSuite()
    {
        var models = Parse("""
            { "Fixture_TakesItsModel": [ { "$name": "labelled", "$labels": [ "smoke", "PhoneOnly", "desktoponly", "Narration", "Phone" ], "kind": "one", "count": 1 } ] }
            """);

        var problems = ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests), models);

        await Assert.That(problems.Select(problem => problem[..problem.IndexOf(" is a category", StringComparison.Ordinal)])).IsEquivalentTo(new[]
        {
            $"{Source}: Fixture_TakesItsModel[0] (labelled): $labels: \"PhoneOnly\"",
            $"{Source}: Fixture_TakesItsModel[0] (labelled): $labels: \"desktoponly\"",
            $"{Source}: Fixture_TakesItsModel[0] (labelled): $labels: \"Narration\"",
        });
        await Assert.That(problems[0]).Contains($"({string.Join(", ", ScenarioModelsCheck.SuiteCategories)})").And.EndsWith("the method's attributes give it to all its variants, so the test takes it as an attribute or as a method of its own.");
        await Assert.That(ScenarioModelsCheck.SuiteCategories).Contains(PlatformCategories.DisposableProject).And.Contains(PlatformCategories.CertificateKinds);
        await Assert.That(ScenarioModelsCheck.IsSuiteCategory("certificatekinds")).IsTrue();
        await Assert.That(ScenarioModelsCheck.IsSuiteCategory("Elementary")).IsFalse();
    }

    // An embedded .json that is no class's model file, and a file that does not parse, with every problem of it.
    [Test]
    public async Task AResourceWithoutItsClass_AndAFileThatDoesNotParse_AreProblems()
    {
        var resources = new[]
        {
            "_42.Platform.UI.Admin.AutomationTests.Checks.ScenarioModelsTests.json",
            "_42.Platform.UI.Admin.AutomationTests.Tests.Gone.GoneTests.json",
            "_42.Platform.UI.Admin.AutomationTests.Narration.Readme.md",
        };

        await Assert.That(ScenarioModelsCheck.UnreadResources("Sample", resources, [typeof(ScenarioModelsTests)]).Single()).IsEqualTo(
            "_42.Platform.UI.Admin.AutomationTests.Tests.Gone.GoneTests.json is embedded, but the assembly Sample has no class _42.Platform.UI.Admin.AutomationTests.Tests.Gone.GoneTests, so no test reads it; a model file is <Class>.json next to <Class>.cs, in the folder of the class's namespace.");

        var broken = Assert.Throws<ScenarioModelException>(() => Parse("""{ "Fixture_TakesItsModel": [ { "kind": "one" }, { "$name": "b", "$what": 1 } ] }"""));
        var problems = ScenarioModelsCheck.ProblemsOf(typeof(ScenarioModelsTests), _ => throw broken, NoVariants);

        await Assert.That(broken.Problems.Count).IsEqualTo(2);
        await Assert.That(problems).IsEquivalentTo(broken.Problems);
        await Assert.That(ScenarioModelsCheck.ProblemsOf(typeof(ScenarioModelsTests), _ => null, NoVariants)).IsEmpty();
    }

    // A test of a case has a model with data or [NoInputModel] with a reason, never both, and none that takes data has a
    // reason.
    [Test]
    [Arguments(nameof(Shapes.WithModel), null)]
    [Arguments(nameof(Shapes.WithVariantsOfCases), null)]
    [Arguments(nameof(Shapes.WithAReason), null)]
    [Arguments(nameof(Shapes.WithoutACase), null)]
    [Arguments(nameof(Shapes.WithAReasonAndAToken), null)]
    [Arguments(nameof(Shapes.WithAnEmptyModelOfNoCase), null)]
    [Arguments(nameof(ShapesOfOneCase.WithTheCaseOfItsClass), "links a case, but has no input model and does not say why; give it an entry in ShapesOfOneCase.json (JsonModels.Read), or [NoInputModel(\"<reason>\")] when it creates, enters and generates nothing, and picks nothing as its parameter.")]
    [Arguments(nameof(Shapes.WithNeither), "links a case, but has no input model and does not say why; give it an entry in Shapes.json (JsonModels.Read), or [NoInputModel(\"<reason>\")] when it creates, enters and generates nothing, and picks nothing as its parameter.")]
    [Arguments(nameof(Shapes.WithDataInCode), "links a case, but has no input model and does not say why; give it an entry in Shapes.json (JsonModels.Read), or [NoInputModel(\"<reason>\")] when it creates, enters and generates nothing, and picks nothing as its parameter.")]
    [Arguments(nameof(Shapes.WithBoth), "has an input model in Shapes.json and [NoInputModel]; remove the one that is not true.")]
    [Arguments(nameof(Shapes.WithAReasonOnly), "has [NoInputModel], but links no case; only a test of a case needs a model or a reason.")]
    [Arguments(nameof(Shapes.WithoutAReason), "has [NoInputModel] without a reason; say in one sentence what the test does.")]
    [Arguments(nameof(Shapes.WithAReasonAndAParameter), "has [NoInputModel], but takes data (FixtureModel model, [MethodDataSource]); give it an entry in Shapes.json (JsonModels.Read) instead.")]
    [Arguments(nameof(Shapes.WithAReasonAndArguments), "has [NoInputModel], but takes data (Int32 count, [Arguments]); give it an entry in Shapes.json (JsonModels.Read) instead.")]
    [Arguments(nameof(Shapes.WithEmptyModels), "has an input model without data in Shapes.json (b, c); give the variant what the test creates, enters, generates and picks, or remove the entry and say with [NoInputModel(\"<reason>\")] what the test does.")]
    [Arguments(nameof(Shapes.WithAnEmptyModelOfACase), "has an input model without data in Shapes.json (b); give the variant what the test creates, enters, generates and picks, or remove the entry and say with [NoInputModel(\"<reason>\")] what the test does.")]
    public async Task ATestOfACase_HasAModelOrSaysWhyNot(string shape, string? problem)
    {
        var models = ScenarioModels.Parse(
            $$"""
            {
              "{{nameof(Shapes.WithModel)}}": [ { "$name": "a", "count": 1 } ],
              "{{nameof(Shapes.WithVariantsOfCases)}}": { "$shared": { "count": 1 }, "$variants": [ { "$name": "a", "$case": 12 } ] },
              "{{nameof(Shapes.WithBoth)}}": [ { "$name": "a", "count": 1 } ],
              "{{nameof(Shapes.WithEmptyModels)}}": [ { "$name": "a", "count": 1 }, { "$name": "b" }, { "$name": "c", "$labels": [ "smoke" ] } ],
              "{{nameof(Shapes.WithAnEmptyModelOfACase)}}": [ { "$name": "a" }, { "$name": "b", "$case": 12 } ],
              "{{nameof(Shapes.WithAnEmptyModelOfNoCase)}}": [ { "$name": "a" } ],
            }
            """,
            "Shapes.json");

        var method = Shape(shape);

        await Assert.That(ScenarioModelsCheck.ModelProblem(method, models)).IsEqualTo(problem is null ? null : $"{method.DeclaringType!.Name}.{shape} {problem}");
    }

    // The [Test] methods of a class, also of one without a model file; a file that does not parse is one problem, not one
    // of every test.
    [Test]
    public async Task TheTestsOfAClass_NeedItsModels()
    {
        var missing = ScenarioModelsCheck.UnmodelledTests(typeof(Tests.KeyValues.KeyValueImportExportTests), _ => null);
        var broken = Assert.Throws<ScenarioModelException>(() => Parse("""{ "Any": [ { "kind": "one" } ] }"""));

        await Assert.That(missing).Contains(problem => problem.StartsWith("KeyValueImportExportTests.KeyValues_ImportReplaceUnderPrefix_UndoRestores links a case, but has no input model", StringComparison.Ordinal));
        await Assert.That(ScenarioModelsCheck.UnmodelledTests(typeof(Tests.KeyValues.KeyValueImportExportTests), _ => throw broken).Single())
            .Matches(new Regex("^KeyValueImportExportTests: KeyValueImportExportTests\\.json does not parse, so its \\d+ tests are not checked\\.$"));
        await Assert.That(ScenarioModelsCheck.UnmodelledTests(typeof(ScenarioModelsTests), _ => null)).IsEmpty();
    }

    // The data sources of TestDataRow<…> are called: JsonModels.Read of a class without models throws, and so does a
    // source that fails while it is enumerated; a source of plain values is not called, and one in another class works.
    [Test]
    public async Task ADataSourceOfRows_ThatThrows_IsAProblem()
    {
        var withoutModels = ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithoutModels)), null, NoVariants).Single();
        await Assert.That(withoutModels).StartsWith($"Shapes.WithoutModels: its data source Shapes.ReadModels throws: Shapes.json: the assembly {typeof(Shapes).Assembly.GetName().Name} has no resource {ScenarioModels.ResourceNameOf(typeof(Shapes))}, the JSON models of {typeof(Shapes).FullName}.");

        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.Lazily)), null, NoVariants).Single())
            .IsEqualTo("Shapes.Lazily: its data source Shapes.FailLazily throws InvalidOperationException: The rows are not there.");
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithPlainValues)), null, NoVariants)).IsEmpty();
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithRowsElsewhere)), null, NoVariants)).IsEmpty();
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(typeof(ScenarioModelsTests).GetMethod(nameof(Fixture_TakesItsModel))!, null, NoVariants)).IsEmpty();
    }

    // The rows of a method with a key in the model file are the key's variants, all of them and no others: rows written in
    // code next to a key that nothing reads, a part of the variants, or other values under their names are a problem.
    [Test]
    [Arguments(nameof(Shapes.WithNamedRows), """[ { "$name": "one", "kind": "one", "count": 1 } ]""", null)]
    [Arguments(nameof(Shapes.WithOneRow), """[ { "$name": "one", "kind": "one", "count": 1 } ]""", null)]
    [Arguments(nameof(Shapes.WithNamedRows), """[ { "$name": "one", "kind": "one", "count": 5 } ]""", "Shapes.NamedRows returns other values than Shapes.json for WithNamedRows(one); return the rows of JsonModels.Read as they are, or remove the key WithNamedRows.")]
    [Arguments(nameof(Shapes.WithNamedRows), """[ { "$name": "one", "colour": "red" } ]""", "Shapes.NamedRows returns other values than Shapes.json for WithNamedRows(one); return the rows of JsonModels.Read as they are, or remove the key WithNamedRows.")]
    [Arguments(nameof(Shapes.WithNamedRows), """[ { "$name": "one", "count": 1 }, { "$name": "two", "count": 2 } ]""", "Shapes.NamedRows does not return the variants of Shapes.json: it returns WithNamedRows(one), and the file has WithNamedRows(one), WithNamedRows(two); return the rows of JsonModels.Read as they are, or remove the key WithNamedRows.")]
    [Arguments(nameof(Shapes.WithRowsElsewhere), """[ { "$name": "one", "count": 1 } ]""", "ScenarioModelsTests.FixtureRows does not return the variants of Shapes.json: it returns a row without a name, and the file has WithRowsElsewhere(one); return the rows of JsonModels.Read as they are, or remove the key WithRowsElsewhere.")]
    [Arguments(nameof(Shapes.WithRowsOfAType), """[ { "$name": "one", "kind": "one", "count": 1 } ]""", null)]
    [Arguments(nameof(Shapes.WithNoRowsOfAType), """[ { "$name": "one", "count": 1 } ]""", "Shapes.NoRowsOfAType does not return the variants of Shapes.json: it returns no row, and the file has WithNoRowsOfAType(one); return the rows of JsonModels.Read as they are, or remove the key WithNoRowsOfAType.")]
    [Arguments(nameof(Shapes.WithNoRows), """[ { "$name": "one", "count": 1 } ]""", "Shapes.NoRows does not return the variants of Shapes.json: it returns no row, and the file has WithNoRows(one); return the rows of JsonModels.Read as they are, or remove the key WithNoRows.")]
    [Arguments(nameof(Shapes.WithPlainValues), """[ { "$name": "one", "count": 1 } ]""", "Shapes.PlainValues is no static method that returns TestDataRow<…> or a collection of it, but Shapes.json has the key WithPlainValues; a test with JSON models takes its variants from JsonModels.Read.")]
    [Arguments(nameof(Shapes.WithRowsByFunction), """[ { "$name": "one", "count": 1 } ]""", "Shapes.RowsByFunction is no static method that returns TestDataRow<…> or a collection of it, but Shapes.json has the key WithRowsByFunction; a test with JSON models takes its variants from JsonModels.Read.")]
    public async Task ADataSourceBesideAKey_ReturnsTheVariantsOfTheKey(string shape, string variants, string? problem)
    {
        var models = ScenarioModels.Parse($$"""{ "{{shape}}": {{variants}} }""", "Shapes.json");

        await Assert.That(string.Join(Environment.NewLine, ScenarioModelsCheck.DataSourceProblems(Shape(shape), models, NoVariants)))
            .IsEqualTo(problem is null ? string.Empty : $"Shapes.{shape}: its data source {problem}");
    }

    // The check over a class compares the rows with the class's file: the fixture's one row is written in code.
    [Test]
    public async Task AClassWithRowsInCode_NextToItsModels_IsAProblem()
    {
        var models = Parse("""{ "Fixture_TakesItsModel": [ { "$name": "one", "kind": "one", "count": 1 } ] }""");

        await Assert.That(ScenarioModelsCheck.ProblemsOf(typeof(ScenarioModelsTests), _ => models, NoVariants).Single())
            .StartsWith($"ScenarioModelsTests.Fixture_TakesItsModel: its data source ScenarioModelsTests.FixtureRows does not return the variants of {Source}: it returns a row without a name, and the file has Fixture_TakesItsModel(one);");
    }

    // Rows with the names of another method's variants are read with a wrong typeof or nameof, whether the method has a key
    // or not, and also when the other method is in another class. The names that a plain test gives its own rows are its
    // own business.
    [Test]
    public async Task ADataSourceOfAnotherTest_IsAProblem()
    {
        const string problem = "Shapes.WithRowsOfAnotherTest: its data source Shapes.NamedRows returns the variants of another test: WithNamedRows(one); JsonModels.Read takes typeof(Shapes) and nameof(WithRowsOfAnotherTest).";
        var models = ScenarioModels.Parse("""{ "WithNamedRows": [ { "$name": "one", "kind": "one", "count": 1 } ], "WithRowsOfAnotherTest": [ { "$name": "one", "kind": "one", "count": 1 } ] }""", "Shapes.json");
        var variants = ScenarioModelsCheck.VariantNames([typeof(ScenarioModelsTests), typeof(Shapes)], type => type == typeof(Shapes) ? models : null);

        await Assert.That(variants).IsEquivalentTo(new[] { "WithNamedRows(one)", "WithRowsOfAnotherTest(one)" });
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithRowsOfAnotherTest)), models, variants).Single()).IsEqualTo(problem);
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithRowsOfAnotherTest)), null, variants).Single()).IsEqualTo(problem);
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithNamedRows)), models, variants)).IsEmpty();
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithNamesOfItsOwn)), models, variants)).IsEmpty();
    }

    // A file that does not parse has no names; its problems are those of its class.
    [Test]
    public async Task TheNamesOfTheVariants_LeaveOutABrokenFile()
    {
        var broken = Assert.Throws<ScenarioModelException>(() => Parse("""{ "Any": [ { "kind": "one" } ] }"""));

        await Assert.That(ScenarioModelsCheck.VariantNames([typeof(ScenarioModelsTests)], _ => throw broken)).IsEmpty();
        await Assert.That(ScenarioModelsCheck.VariantNames(typeof(ScenarioModelsTests).Assembly.GetTypes(), ScenarioModels.Find)).Contains("MonitorAudit_ApplyFilters_NarrowsEvents(yesterday-and-today)");
    }

    private static ScenarioModelFile Parse(string json)
    {
        return ScenarioModels.Parse(json, Source);
    }

    private static MethodInfo Shape(string name)
    {
        return typeof(Shapes).GetMethod(name) ?? typeof(ShapesOfOneCase).GetMethod(name)!;
    }

    // The model of the fixture: two members, both required.
    public sealed record FixtureModel(FixtureKind Kind, int Count);

    // The rows of a test as a collection type of their own, which is not generic.
    public sealed class FixtureRowList : List<TestDataRow<FixtureModel>>;

    // Methods that TUnit does not run (no [Test]): with data sources for ScenarioModelsCheck.DataSourceProblems, and with
    // cases and reasons for ScenarioModelsCheck.ModelProblem.
    private static class Shapes
    {
        [MethodDataSource(nameof(ReadModels))]
        public static void WithoutModels(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(FailLazily))]
        public static void Lazily(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(PlainValues))]
        public static void WithPlainValues(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(typeof(ScenarioModelsTests), nameof(FixtureRows))]
        public static void WithRowsElsewhere(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(NamedRows))]
        public static void WithNamedRows(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(NamedRows))]
        public static void WithRowsOfAnotherTest(FixtureModel model)
        {
            _ = model;
        }

        // A plain test that names its rows as it likes.
        [MethodDataSource(nameof(RowsWithNamesOfTheirOwn))]
        public static void WithNamesOfItsOwn(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(OneRow))]
        public static void WithOneRow(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(RowsByFunction))]
        public static void WithRowsByFunction(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(NoRows))]
        public static void WithNoRows(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(RowsOfAType))]
        public static void WithRowsOfAType(FixtureModel model)
        {
            _ = model;
        }

        [MethodDataSource(nameof(NoRowsOfAType))]
        public static void WithNoRowsOfAType(FixtureModel model)
        {
            _ = model;
        }

        [TestCase(1)]
        public static void WithModel(FixtureModel model)
        {
            _ = model;
        }

        public static void WithVariantsOfCases(FixtureModel model)
        {
            _ = model;
        }

        [TestCase(1)]
        [NoInputModel("It only opens a page and looks at it.")]
        public static void WithAReason()
        {
        }

        public static void WithoutACase()
        {
        }

        [TestCase(1)]
        public static void WithNeither()
        {
        }

        [TestCase(1)]
        [MethodDataSource(typeof(ScenarioModelsTests), nameof(FixtureRows))]
        public static void WithDataInCode(FixtureModel model)
        {
            _ = model;
        }

        [TestCase(1)]
        [NoInputModel("It only opens a page and looks at it.")]
        public static void WithBoth(FixtureModel model)
        {
            _ = model;
        }

        [TestCase(1)]
        [NoInputModel("It only opens a page and looks at it.")]
        [MethodDataSource(nameof(NamedRows))]
        public static void WithAReasonAndAParameter(FixtureModel model)
        {
            _ = model;
        }

        [TestCase(1)]
        [NoInputModel("It only opens a page and looks at it.")]
        [Arguments(1)]
        public static void WithAReasonAndArguments(int count)
        {
            _ = count;
        }

        // The token of TUnit is no data.
        [TestCase(1)]
        [NoInputModel("It only opens a page and looks at it.")]
        public static void WithAReasonAndAToken(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
        }

        [TestCase(1)]
        public static void WithEmptyModels(FixtureModel model)
        {
            _ = model;
        }

        // The case is on one variant only.
        public static void WithAnEmptyModelOfACase(FixtureModel model)
        {
            _ = model;
        }

        public static void WithAnEmptyModelOfNoCase(FixtureModel model)
        {
            _ = model;
        }

        [NoInputModel("It only opens a page and looks at it.")]
        public static void WithAReasonOnly()
        {
        }

        [TestCase(1)]
        [NoInputModel(" ")]
        public static void WithoutAReason()
        {
        }

        public static IReadOnlyList<TestDataRow<FixtureModel>> ReadModels()
        {
            return JsonModels.Read<FixtureModel>(typeof(Shapes), nameof(WithoutModels));
        }

        public static IEnumerable<TestDataRow<FixtureModel>> FailLazily()
        {
            yield return new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.Two, 2));
            throw new InvalidOperationException("The rows are not there.");
        }

        // As JsonModels.Read names the variants of WithNamedRows.
        public static IEnumerable<TestDataRow<FixtureModel>> NamedRows()
        {
            return [new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.One, 1), DisplayName: $"{nameof(WithNamedRows)}(one)")];
        }

        public static IEnumerable<TestDataRow<FixtureModel>> RowsWithNamesOfTheirOwn()
        {
            return [new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.One, 1), DisplayName: "the first kind")];
        }

        // One row without a collection, as JsonModels.Read(…).Single() gives it.
        public static TestDataRow<FixtureModel> OneRow()
        {
            return new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.One, 1), DisplayName: $"{nameof(WithOneRow)}(one)");
        }

        public static IEnumerable<Func<TestDataRow<FixtureModel>>> RowsByFunction()
        {
            return [OneRow];
        }

        public static IEnumerable<TestDataRow<FixtureModel>> NoRows()
        {
            return [];
        }

        public static FixtureRowList RowsOfAType()
        {
            return [new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.One, 1), DisplayName: $"{nameof(WithRowsOfAType)}(one)")];
        }

        public static FixtureRowList NoRowsOfAType()
        {
            return [];
        }

        public static IEnumerable<FixtureModel> PlainValues()
        {
            throw new InvalidOperationException("Never called.");
        }
    }

    // A method whose case is on its class.
    [TestCase(1)]
    private static class ShapesOfOneCase
    {
        public static void WithTheCaseOfItsClass()
        {
        }
    }
}
