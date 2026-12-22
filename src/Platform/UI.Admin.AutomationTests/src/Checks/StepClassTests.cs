using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A step class never calls Step or StepAsync (StepClassCheck): the step classes of the shared Platform projects and of
// both suites. Plain TUnit tests, no target; skipped when the test assembly runs outside the repository (the sources are
// not at hand).
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class StepClassTests
{
    // The folders with step classes, relative to the repository: the shared Platform projects and the three suites.
    public static readonly IReadOnlyList<string> Folders =
    [
        "src/Platform/Automation.Shared/src",
        "src/Platform/UI.Admin.Automation/src",
        "src/Platform/Cli.Automation/src",
        "src/Platform/UI.Admin.AutomationTests/src",
        "src/Platform/Cli.AutomationTests/src",
        "src/Platform/Journeys.AutomationTests/src",
    ];

    private const string Sample = """
        using _42.Testing.UI.Automation.Runtime;

        public sealed class SampleSteps(TestScope scope)
        {
            public async Task CreateAsync()
            {
                await scope.StepAsync("Create the project");
                await Step(2, "Open it");
                await scope?.StepAsync<int>("Typed");

                // Step(3, "…") in a comment, "StepAsync(…)" in a string and a nameof are no calls.
                var text = "await Step(4, \"Close it\");";
                var names = new[] { nameof(Step), nameof(TestScope.StepAsync) };
                Steps();
            }

            private Task Step(int caseStep, string title) => Task.CompletedTask;

            private void Steps()
            {
            }

            private sealed class Helper
            {
                public Task RunAsync(TestScope scope) => scope.StepAsync("Nested");
            }
        }

        public sealed class SampleTests
        {
            public async Task Project_Create_Opens()
            {
                await Step(1, "Create the project");
            }

            private static class LocalSteps
            {
                public static Task OpenAsync(TestScope scope) => scope.StepAsync("Open");
            }
        }
        """;

    // A type of a Steps folder that does not end in Steps.
    private const string SharedSample = """
        public static class Organization
        {
            public static Task CreateAsync(TestScope scope) => scope.StepAsync("Create");
        }
        """;

    [Test]
    public async Task TheStepClasses_OfTheTestCode_NeverNarrate()
    {
        var fileSystem = new FileSystem();
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            Skip.Test("The test assembly runs outside the repository, so the sources are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        var problems = Folders
            .SelectMany(folder => StepClassCheck.Read(fileSystem, repository, folder))
            .Select(Message)
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheCheck_FindsTheCallsOfAStepClass_WithAndWithoutAReceiver_AlsoInANestedType()
    {
        var calls = StepClassCheck.Parse("Pages/SampleSteps.cs", Sample);

        await Assert.That(calls.Select(call => $"{call.File}:{call.Line}: {call.Class} {call.Method}")).IsEquivalentTo(
        [
            "Pages/SampleSteps.cs:7: SampleSteps StepAsync",
            "Pages/SampleSteps.cs:8: SampleSteps Step",
            "Pages/SampleSteps.cs:9: SampleSteps StepAsync",
            "Pages/SampleSteps.cs:25: SampleSteps StepAsync",
            "Pages/SampleSteps.cs:38: SampleTests.LocalSteps StepAsync",
        ]);
    }

    [Test]
    public async Task TheCheck_TakesEveryTypeOfAStepsFolder_AsAStepClass()
    {
        var calls = StepClassCheck.Parse("src/Steps/Organization.cs", SharedSample);
        var elsewhere = StepClassCheck.Parse("src/Pages/Organization.cs", SharedSample);

        await Assert.That(calls.Select(call => $"{call.File}:{call.Line}: {call.Class} {call.Method}")).IsEquivalentTo(["src/Steps/Organization.cs:3: Organization StepAsync"]);
        await Assert.That(elsewhere).IsEmpty();
    }

    [Test]
    public async Task TheCheck_ReadsTheFolder_WithoutItsBuildOutput()
    {
        var fileSystem = new MockFileSystem(new Dictionary<string, MockFileData>
        {
            ["/repo/project/src/Steps/Organization.cs"] = new(SharedSample),
            ["/repo/project/src/Pages/SampleSteps.cs"] = new(Sample),
            ["/repo/project/src/Tests/ProjectTests.cs"] = new("public sealed class ProjectTests { public Task Create() => Step(1, \"Create\"); }"),
            ["/repo/project/src/obj/Debug/GeneratedSteps.cs"] = new("public sealed class GeneratedSteps { public Task Run() => Step(1, \"Run\"); }"),
            ["/repo/project/src/bin/Debug/Steps/Copy.cs"] = new(SharedSample),
        });

        var calls = StepClassCheck.Read(fileSystem, "/repo", "project/src");

        await Assert.That(calls.Select(call => $"{call.File}:{call.Line}: {call.Class} {call.Method}")).IsEquivalentTo(
        [
            "project/src/Pages/SampleSteps.cs:7: SampleSteps StepAsync",
            "project/src/Pages/SampleSteps.cs:8: SampleSteps Step",
            "project/src/Pages/SampleSteps.cs:9: SampleSteps StepAsync",
            "project/src/Pages/SampleSteps.cs:25: SampleSteps StepAsync",
            "project/src/Pages/SampleSteps.cs:38: SampleTests.LocalSteps StepAsync",
            "project/src/Steps/Organization.cs:3: Organization StepAsync",
        ]);
    }

    [Test]
    public async Task TheMessage_NamesTheFileTheLineAndTheRule()
    {
        var message = Message(new StepClassCall("src/Platform/Automation.Shared/src/Steps/OrganizationSteps.cs", 41, "OrganizationSteps", "StepAsync"));

        await Assert.That(message).IsEqualTo(
            "src/Platform/Automation.Shared/src/Steps/OrganizationSteps.cs:41: OrganizationSteps calls StepAsync(…). A step class never narrates: the test calls Step(n, \"…\") with the number of the step in its own case, and then the step class.");
    }

    private static string Message(StepClassCall call)
    {
        return $"{call.File}:{call.Line}: {call.Class} calls {call.Method}(…). A step class never narrates: the test calls Step(n, \"…\") with the number of the step in its own case, and then the step class.";
    }
}
