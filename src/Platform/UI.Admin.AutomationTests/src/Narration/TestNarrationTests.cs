using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The source reader of the narration check (TestNarration), on sources written here: no target, no Testiny.
public sealed class TestNarrationTests
{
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

        var tests = TestNarration.Parse("Annotations/Sample.cs", source);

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

        var steps = TestNarration.Parse("Annotations/Sample.cs", source)[0].Steps;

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
        var plain = TestNarration.Parse("Annotations/Sample.cs", $"public sealed class Sample\n{{\n{method}\n}}")[0];
        var linked = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-1\")]\npublic sealed class Sample\n{{\n{method}\n}}")[0];
        var relinked = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-2\")]\npublic sealed class Sample\n{{\n{method}\n}}")[0];
        var phone = TestNarration.Parse("Annotations/Sample.cs", $"[TestCase(\"TC-1\")]\n[PhoneOnly]\npublic sealed class Sample\n{{\n{method}\n}}")[0];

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

    private static MethodDeclarationSyntax TestNarrationMethod(string method)
    {
        return CSharpSyntaxTree.ParseText($"class C\n{{\n{method}\n}}").GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
    }
}
