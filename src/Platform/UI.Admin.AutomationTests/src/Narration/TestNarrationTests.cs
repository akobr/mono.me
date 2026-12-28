using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The source reader of the narration check (TestNarration), on sources written here: no target, no Testiny service; the
// case ids in Testiny's canonical form, as the suite's case system has them.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class TestNarrationTests
{
    // A class with a test of variants and a plain one, and the class's case.
    private const string WithVariants = """
        [TestCase("TC-9")]
        public sealed class SampleTests
        {
            public static IEnumerable<TestDataRow<SampleModel>> Kinds() => JsonModels.Read<SampleModel>(typeof(SampleTests), nameof(Restore));

            [Test]
            [MethodDataSource(nameof(Kinds))]
            public async Task Restore(SampleModel model)
            {
                await Step(1, "Open");
                await Step(2, "Restore");
            }

            [Test]
            public async Task Plain() { await Step(1, "Open"); }
        }
        """;

    private const string Models = """
        {
          // The variants of Restore.
          "Restore": [
            { "$name": "type", "$case": "TC-12", "kind": "type", "count": 1 },
            { "$name": "annotation", "kind": "annotation", "count": 2 },
            { "$name": "later", "$skip": "not yet", "kind": "other", "count": 3 },
          ],
        }
        """;

    private static readonly Func<string, string?> Testiny = TestinyReporterProvider.Instance.NormalizeCaseId;

    [Test]
    public async Task Cases_JoinTheMethodAndClassLinks_InTheirCanonicalForm()
    {
        const string source = """
            [TestCase("TC-18")]
            public sealed class Sample
            {
                [Test]
                [TestCase("TC-2")]
                [TestCase(2)]
                public async Task Both() { }

                [Test]
                public async Task ClassOnly() { }
            }
            """;

        var tests = TestNarration.Parse("Annotations/Sample.cs", source, Testiny);

        await Assert.That(tests[0].Cases).IsEquivalentTo(["2", "18"]);
        await Assert.That(tests[1].Cases).IsEquivalentTo(["18"]);
    }

    [Test]
    public async Task Steps_ResolveConstants_AndMarkWhatTheyCannotRead()
    {
        const string source = """
            public sealed class Sample
            {
                private const int Second = 2;

                [Test]
                [TestCase(1)]
                public async Task Narrated()
                {
                    const int Third = 3;
                    await Step("Preparation");
                    await Step(1, "Open");
                    await Step(Second, "Save");
                    await Step(Third, $"Check {1}");
                    await Step(Next(), "Again");
                }
            }
            """;

        var steps = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0].Steps;

        await Assert.That(steps.Select(step => step.Number)).IsEquivalentTo(new int?[] { null, 1, 2, 3, null });
        await Assert.That(steps.Select(step => step.Unresolved)).IsEquivalentTo([false, false, false, false, true]);
    }

    [Test]
    public async Task SourceHash_ChangesWithTheClassLinksAndLayout_AndKeepsTheMethodHashWithoutThem()
    {
        const string method = """
                [Test]
                public async Task Narrated() { await Step(1, "Open"); }
            """;
        var plain = TestNarration.Parse("Annotations/Sample.cs", $"public sealed class Sample\n{{\n{method}\n}}", Testiny)[0];
        var linked = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-1\")]\npublic sealed class Sample\n{{\n{method}\n}}", Testiny)[0];
        var relinked = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-2\")]\npublic sealed class Sample\n{{\n{method}\n}}", Testiny)[0];
        var phone = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-1\")]\n[PhoneOnly]\npublic sealed class Sample\n{{\n{method}\n}}", Testiny)[0];

        await Assert.That(plain.SourceHash).IsEqualTo(TestNarration.HashOf(TestNarrationMethod(method)));
        await Assert.That(new[] { plain.SourceHash, linked.SourceHash, relinked.SourceHash, phone.SourceHash }.Distinct().Count()).IsEqualTo(4);
    }

    [Test]
    public async Task Steps_WithATextInAVariable_AreNumbered_AndConstantsResolveByScope()
    {
        const string source = """
            public sealed class Sample
            {
                private const int First = 2;

                [Test]
                public async Task Narrated()
                {
                    const string Title = "Repeat";
                    const int Repeat = 1;
                    await Step(Repeat, Title);
                    if (true)
                    {
                        const int First = 1;
                        await Step(First, "Inside");
                    }

                    await Step(First, "Outside");
                    await Step(Unknown, Title);
                }
            }
            """;

        var steps = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0].Steps;

        await Assert.That(steps.Select(step => step.Number)).IsEquivalentTo(new int?[] { 1, 1, 2, null });
        await Assert.That(steps.Select(step => step.Unresolved)).IsEquivalentTo([false, false, false, true]);
    }

    [Test]
    public async Task Steps_ReadThisStep_AndAVariableHidesTheClassConstant()
    {
        const string source = """
            public sealed class Sample
            {
                private const int First = 1;

                [Test]
                public async Task Narrated(int second)
                {
                    await this.Step(First, "Open");
                    var First = 2;
                    await Step(First, "Again");
                    await Step(second, "Save");
                }
            }
            """;

        var steps = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0].Steps;

        await Assert.That(steps.Select(step => step.Number)).IsEquivalentTo(new int?[] { 1, null, null });
        await Assert.That(steps.Select(step => step.Unresolved)).IsEquivalentTo([false, true, true]);
    }

    [Test]
    public async Task Steps_InALambdaOrALocalFunction_AreNotTheTests()
    {
        const string source = """
            public sealed class Sample
            {
                [Test]
                public async Task Narrated()
                {
                    Func<Task> later = async () => await Step(1, "Open");
                    async Task Local() => await Step(2, "Save");
                    await Step(3, "Check");
                }
            }
            """;

        var steps = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0].Steps;

        await Assert.That(steps.Select(step => step.Number)).IsEquivalentTo(new int?[] { 3 });
    }

    [Test]
    public async Task Cases_KeepABlankLink_OutOfTheCases_AndCountIt()
    {
        const string source = """
            public sealed class Sample
            {
                [Test]
                [TestCase("")]
                [TestCase("TC-2")]
                public async Task Linked() { }
            }
            """;

        var test = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0];

        await Assert.That(test.Cases).IsEquivalentTo(["2"]);
        await Assert.That(test.BlankCases).IsEqualTo(1);
    }

    [Test]
    public async Task SourceHash_ChangesWithAClassConstantTheTestUses()
    {
        var before = TestNarration.Parse("Annotations/Sample.cs", WithConstants(2, 1), Testiny)[0];
        var other = TestNarration.Parse("Annotations/Sample.cs", WithConstants(2, 5), Testiny)[0];
        var after = TestNarration.Parse("Annotations/Sample.cs", WithConstants(3, 1), Testiny)[0];

        await Assert.That(other.SourceHash).IsEqualTo(before.SourceHash);
        await Assert.That(after.SourceHash).IsNotEqualTo(before.SourceHash);
    }

    [Test]
    public async Task SourceHash_ChangesWithAConstantThatAUsedConstantUses()
    {
        var before = TestNarration.Parse("Annotations/Sample.cs", WithPrefix("Open"), Testiny)[0];
        var after = TestNarration.Parse("Annotations/Sample.cs", WithPrefix("Show"), Testiny)[0];

        await Assert.That(after.SourceHash).IsNotEqualTo(before.SourceHash);
    }

    // The hash of a test without models is the hash of its tokens, as before the models: its published recordings stay
    // current. The literal is the hash of "[ Test ] [ TestCase ( "TC-1" ) ] public async Task Narrated ( ) { await Step
    // ( 1 , "Open" ) ; }".
    [Test]
    public async Task SourceHash_OfATestWithoutModels_IsTheHashOfItsTokens()
    {
        const string source = """
            public sealed class Sample
            {
                [Test]
                [TestCase("TC-1")]
                public async Task Narrated()
                {
                    // A comment and the layout do not count.
                    await Step(1, "Open");
                }
            }
            """;

        var test = TestNarration.Parse("Annotations/Sample.cs", source, Testiny)[0];

        await Assert.That(test.SourceHash).IsEqualTo("sha256:0f1862e297ff7803205dd8c916210e9805cf5f2df5347a2eb50a741a1e183234");
        await Assert.That(test.MethodHash).IsEqualTo(test.SourceHash);
        await Assert.That(test.Variant).IsNull();
        await Assert.That(test.Name).IsEqualTo("Sample.Narrated");
        await Assert.That(test.MethodName).IsEqualTo(test.Name);

        // Why it has no input model is nothing its recording shows.
        var reasoned = TestNarration.Parse("Annotations/Sample.cs", source.Replace("[TestCase(\"TC-1\")]", "[TestCase(\"TC-1\")]\n    [NoInputModel(\"It only opens a page.\")]", StringComparison.Ordinal), Testiny)[0];
        await Assert.That(reasoned.SourceHash).IsEqualTo(test.SourceHash);

        // Nor is a constant that only the reason uses.
        var constant = source
            .Replace("    [Test]", "    private const string Looks = \"It only opens a page.\";\n\n    [Test]", StringComparison.Ordinal)
            .Replace("[TestCase(\"TC-1\")]", "[TestCase(\"TC-1\")]\n    [NoInputModel(Looks)]", StringComparison.Ordinal);
        await Assert.That(TestNarration.Parse("Annotations/Sample.cs", constant, Testiny)[0].SourceHash).IsEqualTo(test.SourceHash);
    }

    // A method with variants in the class's models is one test per variant: its $case alone, else the method's and the
    // class's links; the method's steps; the variant's name; Skipped with a $skip. A method without a key, and a class
    // without models, are one test as before.
    [Test]
    public async Task Variants_AreOneTestEach_WithTheirCase()
    {
        var tests = TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny, ModelsOf(Models));
        var plain = TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny);

        await Assert.That(tests.Select(test => test.Name)).IsEquivalentTo(new[]
        {
            "SampleTests.Restore(type)",
            "SampleTests.Restore(annotation)",
            "SampleTests.Restore(later)",
            "SampleTests.Plain",
        });
        await Assert.That(tests.Select(test => string.Join(",", test.Cases))).IsEquivalentTo(new[] { "12", "9", "9", "9" });
        await Assert.That(tests.Select(test => test.Skipped)).IsEquivalentTo([false, false, true, false]);
        await Assert.That(tests.Take(3).Select(test => test.MethodName).Distinct()).IsEquivalentTo(["SampleTests.Restore"]);
        await Assert.That(tests.Take(3).All(test => test.Steps.Select(step => step.Number).SequenceEqual(new int?[] { 1, 2 }))).IsTrue();
        await Assert.That(tests[0].Line).IsEqualTo(tests[1].Line);
        await Assert.That(plain.Select(test => test.Name)).IsEquivalentTo(["SampleTests.Restore", "SampleTests.Plain"]);
        await Assert.That(tests[3].SourceHash).IsEqualTo(plain[1].SourceHash);
        await Assert.That(plain[0].SourceHash).IsEqualTo(plain[0].MethodHash);
    }

    // A variant's source hash covers the method's tokens, its model's ModelHash and its $case: a model that only
    // reorders its keys or changes a comment keeps it, a value or the $case changes it, $labels and $skip do not count;
    // the method hash stays the method's.
    [Test]
    public async Task SourceHash_OfAVariant_CoversItsModelAndItsCase()
    {
        var tests = TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny, ModelsOf(Models));
        var method = TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny)[0];
        var variants = ScenarioModels.Parse(Models, "SampleTests.json").VariantsOf("Restore");

        var reordered = Hashes(Models.Replace("\"kind\": \"type\", \"count\": 1", "\"count\": 1, \"kind\": \"type\"", StringComparison.Ordinal).Replace("// The variants of Restore.", "// Reordered.", StringComparison.Ordinal));
        var value = Hashes(Models.Replace("\"kind\": \"type\", \"count\": 1", "\"kind\": \"type\", \"count\": 4", StringComparison.Ordinal));
        var relinked = Hashes(Models.Replace("\"$case\": \"TC-12\"", "\"$case\": 13", StringComparison.Ordinal));
        var labelled = Hashes(Models.Replace("\"$name\": \"type\",", "\"$name\": \"type\", \"$labels\": [ \"smoke\" ], \"$skip\": \"later\",", StringComparison.Ordinal));

        await Assert.That(tests.Take(3).Select(test => test.MethodHash).Distinct()).IsEquivalentTo([method.SourceHash]);
        await Assert.That(tests.Take(3).Select(test => test.SourceHash).Append(method.SourceHash).Distinct().Count()).IsEqualTo(4);
        await Assert.That(variants[0].ModelHash).IsNotEqualTo(variants[1].ModelHash);
        await Assert.That(reordered[0]).IsEqualTo(tests[0].SourceHash);
        await Assert.That(value[0]).IsNotEqualTo(tests[0].SourceHash);
        await Assert.That(relinked[0]).IsNotEqualTo(tests[0].SourceHash);
        await Assert.That(labelled[0]).IsEqualTo(tests[0].SourceHash);
        await Assert.That(value[1]).IsEqualTo(tests[1].SourceHash);

        IReadOnlyList<string> Hashes(string models)
        {
            return [.. TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny, ModelsOf(models)).Select(test => test.SourceHash)];
        }
    }

    // A model file that does not parse stops the reader with every problem of the file.
    [Test]
    public async Task Models_ThatDoNotParse_Throw()
    {
        var exception = Assert.Throws<ScenarioModelException>(() => TestNarration.Parse("Configurations/SampleTests.cs", WithVariants, Testiny, ModelsOf("""{ "Restore": [ { "kind": "type" }, { "$name": "Bad Name" } ] }""")));

        await Assert.That(exception.Problems.Count).IsEqualTo(2);
        await Assert.That(exception.Problems.All(problem => problem.StartsWith("SampleTests.json: Restore[", StringComparison.Ordinal))).IsTrue();
    }

    // The models of SampleTests, and of no other class.
    private static Func<string, string?> ModelsOf(string models)
    {
        return className => className == "SampleTests" ? models : null;
    }

    private static string WithPrefix(string prefix)
    {
        return $$"""
            public sealed class Sample
            {
                private const string Prefix = "{{prefix}}";
                private const string Title = Prefix + " settings";

                [Test]
                public async Task Narrated() { await Step(1, Title); }
            }
            """;
    }

    private static string WithConstants(int second, int other)
    {
        return $$"""
            public sealed class Sample
            {
                private const int Second = {{second}};
                private const int Other = {{other}};

                [Test]
                public async Task Narrated() { await Step(Second, "Save"); }
            }
            """;
    }

    private static MethodDeclarationSyntax TestNarrationMethod(string method)
    {
        return CSharpSyntaxTree.ParseText($"class C\n{{\n{method}\n}}").GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
    }
}
