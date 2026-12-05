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
}
