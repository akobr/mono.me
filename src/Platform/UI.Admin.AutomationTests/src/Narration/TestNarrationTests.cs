using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The source reader of the narration check (TestNarration), on sources written here: no target, no Testiny service; the
// case ids in Testiny's canonical form, as the suite's case system has them.
[Unreported]
public sealed class TestNarrationTests
{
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
    public async Task MemberHashes_NameEveryVariableOfAField()
    {
        const string source = """
            public sealed class Page
            {
                private readonly string first = "a", second = "b";
            }
            """;

        var hashes = TestNarration.MemberHashes(source);

        await Assert.That(hashes.Keys).IsEquivalentTo(["first", "second"]);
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

    [Test]
    public async Task MemberHashes_NameAnEscapedMember_AsATestUsesIt()
    {
        var hashes = TestNarration.MemberHashes("public sealed class Page { public string @default => \"x\"; }");
        var test = TestNarration.Parse("Annotations/Sample.cs", "public sealed class Sample { [Test] public async Task Uses() { _ = Page.@default; } }", Testiny)[0];

        await Assert.That(hashes.Keys).IsEquivalentTo(["default"]);
        await Assert.That(test.Identifiers.Contains("default")).IsTrue();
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
