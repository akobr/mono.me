using System.Reflection;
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

    // The model files of the assembly: AnnotationDetailTests.json, KeyValueImportExportTests.json, ModelingSchemaTests.json
    // and every one added after them.
    [Test]
    public async Task TheModelsOfTheAssembly_MatchTheirTests()
    {
        var problems = ScenarioModelsCheck.Problems(typeof(ScenarioModelsTests).Assembly);

        await Assert.That(problems).IsEmpty().Because(
            $"every model file of the admin UI suite belongs to a class, parses, names public [Test] methods with [MethodDataSource] that take their model as their only parameter, binds to it and labels no category of the suite, and every data source of TestDataRow<…> returns its rows:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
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
        var problems = ScenarioModelsCheck.ProblemsOf(typeof(ScenarioModelsTests), _ => throw broken);

        await Assert.That(broken.Problems.Count).IsEqualTo(2);
        await Assert.That(problems).IsEquivalentTo(broken.Problems);
        await Assert.That(ScenarioModelsCheck.ProblemsOf(typeof(ScenarioModelsTests), _ => null)).IsEmpty();
    }

    // The data sources of TestDataRow<…> are called: JsonModels.Read of a class without models throws, and so does a
    // source that fails while it is enumerated; a source of plain values is not called, and one in another class works.
    [Test]
    public async Task ADataSourceOfRows_ThatThrows_IsAProblem()
    {
        var withoutModels = ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithoutModels))).Single();
        await Assert.That(withoutModels).StartsWith($"Shapes.WithoutModels: its data source Shapes.ReadModels throws: Shapes.json: the assembly {typeof(Shapes).Assembly.GetName().Name} has no resource {ScenarioModels.ResourceNameOf(typeof(Shapes))}, the JSON models of {typeof(Shapes).FullName}.");

        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.Lazily))).Single())
            .IsEqualTo("Shapes.Lazily: its data source Shapes.FailLazily throws InvalidOperationException: The rows are not there.");
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithPlainValues)))).IsEmpty();
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(Shape(nameof(Shapes.WithRowsElsewhere)))).IsEmpty();
        await Assert.That(ScenarioModelsCheck.DataSourceProblems(typeof(ScenarioModelsTests).GetMethod(nameof(Fixture_TakesItsModel))!)).IsEmpty();
    }

    private static ScenarioModelFile Parse(string json)
    {
        return ScenarioModels.Parse(json, Source);
    }

    private static MethodInfo Shape(string name)
    {
        return typeof(Shapes).GetMethod(name)!;
    }

    // The model of the fixture: two members, both required.
    public sealed record FixtureModel(FixtureKind Kind, int Count);

    // Methods with data sources that TUnit does not run (no [Test]), for ScenarioModelsCheck.DataSourceProblems.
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

        public static IReadOnlyList<TestDataRow<FixtureModel>> ReadModels()
        {
            return JsonModels.Read<FixtureModel>(typeof(Shapes), nameof(WithoutModels));
        }

        public static IEnumerable<TestDataRow<FixtureModel>> FailLazily()
        {
            yield return new TestDataRow<FixtureModel>(new FixtureModel(FixtureKind.Two, 2));
            throw new InvalidOperationException("The rows are not there.");
        }

        public static IEnumerable<FixtureModel> PlainValues()
        {
            throw new InvalidOperationException("Never called.");
        }
    }
}
