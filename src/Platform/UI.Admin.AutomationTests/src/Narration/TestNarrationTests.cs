using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The source reader of the narration check (TestNarration), on sources written here: no target, no Testiny.
[Unreported]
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

        var tests = TestNarration.ReadSource("Annotations/Sample.cs", source);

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

        var steps = TestNarration.ReadSource("Annotations/Sample.cs", source)[0].Steps;

        await Assert.That(steps.Select(step => step.Number)).IsEquivalentTo(new int?[] { null, 1, 2, 3, null });
        await Assert.That(steps.Select(step => step.Unresolved)).IsEquivalentTo([false, false, false, false, true]);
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

        var steps = TestNarration.ReadSource("Annotations/Sample.cs", source)[0].Steps;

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

        var steps = TestNarration.ReadSource("Annotations/Sample.cs", source)[0].Steps;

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

        var steps = TestNarration.ReadSource("Annotations/Sample.cs", source)[0].Steps;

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

        var test = TestNarration.ReadSource("Annotations/Sample.cs", source)[0];

        await Assert.That(test.Cases).IsEquivalentTo(["2"]);
        await Assert.That(test.BlankCases).IsEqualTo(1);
    }
}
