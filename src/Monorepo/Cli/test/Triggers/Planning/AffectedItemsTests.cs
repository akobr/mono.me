using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Planning;

public class AffectedItemsTests
{
    [Fact]
    public void AChangeReachesEverythingThatUsesIt()
    {
        var plan = CreateScenario().WithCommit("feat: x", "src/A/Core/src/Core.cs").CreatePlan();

        GetItems(plan).ShouldBe(["src/A/App", "src/A/Core", "src/A/Lib"]);

        var app = plan.Items.Single(item => item.Path == "src/A/App");
        app.Reasons.ShouldBe([new TriggerReason(ReasonKind.Dependency) { Via = "src/A/Lib", From = "src/A/App/src/App.csproj" }]);

        var core = plan.Items.Single(item => item.Path == "src/A/Core");
        core.Reasons.ShouldBe([new TriggerReason(ReasonKind.Changed) { File = "src/A/Core/src/Core.cs", Commit = "commit1" }]);
    }

    [Fact]
    public void AChangeOfTestsReachesNobodyElse()
    {
        var plan = CreateScenario().WithCommit("test: x", "src/A/Core/test/CoreTests.cs").CreatePlan();

        GetItems(plan).ShouldBe(["src/A/Core"]);
    }

    [Fact]
    public void AReferenceOfTestsIsNotOneOfTheUsers()
    {
        // The tests of Lib use Testing, and App uses Lib: App has nothing to do with Testing.
        var plan = CreateScenario().WithCommit("fix: x", "src/A/Testing/src/Testing.cs").CreatePlan();

        GetItems(plan).ShouldBe(["src/A/Lib", "src/A/Testing"]);
    }

    [Fact]
    public void AFileNextToTheProjectsCanMatterToAll()
    {
        var plan = CreateScenario().WithCommit("build: x", "src/A/Core/build.ps1").CreatePlan();

        GetItems(plan).ShouldBe(["src/A/App", "src/A/Core", "src/A/Lib"]);
    }

    [Fact]
    public void AnInheritedFileAppliesToItsFolder()
    {
        var plan = CreateScenario().WithCommit("build: x", "src/A/Directory.Build.props").CreatePlan();

        GetItems(plan).ShouldBe(["src/A", "src/A/App", "src/A/Core", "src/A/Lib", "src/A/Testing"]);
        plan.Items.ShouldAllBe(item => item.Reasons.Count(reason => reason.Kind == ReasonKind.Inherited) == 1);
    }

    [Fact]
    public void AnInheritedFileOfTestsAppliesToItsItem()
    {
        // The rule for the file comes before the one for the tests. It is broader than needed, and never too narrow.
        var plan = CreateScenario().WithCommit("test: x", "src/A/Lib/test/Directory.Build.props").CreatePlan();

        GetItems(plan).ShouldBe(["src/A/App", "src/A/Lib"]);
    }

    [Theory]
    [InlineData("global.json", "global.json")]
    [InlineData("**/version.json", "src/A/version.json")]
    public void AnIgnoredFileIsNeitherSharedNorInherited(string ignored, string file)
    {
        var plan = CreateScenario($$"""{ "triggers": { "ignore": ["{{ignored}}"] } }""").WithCommit("build: x", file).CreatePlan();

        GetItems(plan).ShouldBeEmpty();
        plan.IgnoredFiles.ShouldBe([file]);
    }

    [Fact]
    public void AFileThatAnotherProjectReadsAffectsItsOwnerToo()
    {
        var plan = CreateScenario()
            .WithFile("src/B/Tool/Tool.csproj", Projects.Containing("""<EmbeddedResource Include="..\..\A\Core\src\data.json" />"""))
            .WithCommit("fix: x", "src/A/Core/src/data.json")
            .CreatePlan();

        GetItems(plan).ShouldBe(["src/A/App", "src/A/Core", "src/A/Lib", "src/B/Tool"]);
    }

    [Theory]
    [InlineData("global.json", ReasonKind.Shared)]
    [InlineData("Directory.Packages.props", ReasonKind.Inherited)]
    public void AFileOfTheRepositoryReachesEveryItem(string file, ReasonKind expected)
    {
        var plan = CreateScenario().WithCommit("build: x", file).CreatePlan();

        GetItems(plan).ShouldBe([".", "src/A", "src/A/App", "src/A/Core", "src/A/Lib", "src/A/Testing", "src/B", "src/B/Tool"]);
        plan.Items.ShouldAllBe(item => item.Reasons[0].Kind == expected);
    }

    [Fact]
    public void AnIgnoredFileCountsOnlyWhereItIsRead()
    {
        var plan = CreateScenario("""{ "triggers": { "ignore": ["**/*.md"] } }""")
            .WithFile("src/B/Tool/Tool.csproj", Projects.Containing("""<EmbeddedResource Include="..\..\..\docs\help.md" />"""))
            .WithCommit("docs: x", "docs/help.md", "docs/other.md", "src/A/Core/readme.md")
            .CreatePlan();

        GetItems(plan).ShouldBe(["src/B/Tool"]);
        plan.Items[0].Reasons.ShouldBe([new TriggerReason(ReasonKind.Input) { File = "docs/help.md", Commit = "commit1" }]);
        plan.IgnoredFiles.ShouldBe(["docs/other.md", "src/A/Core/readme.md"]);
    }

    [Fact]
    public void AManualDependencyOnAWorksteadIsOneOnEverythingInIt()
    {
        var plan = CreateScenario("""{ "items": [{ "path": "src/B/Tool", "dependencies": ["src/A"] }] }""")
            .WithCommit("fix: x", "src/A/Testing/src/Testing.cs")
            .CreatePlan();

        GetItems(plan).ShouldBe(["src/A/Lib", "src/A/Testing", "src/B/Tool"]);
        plan.Items.Last().Reasons.Single().From.ShouldBe("mrepo.json");
    }

    [Fact]
    public void ManualDependenciesCanHaveACycle()
    {
        var plan = CreateScenario("""{ "items": [{ "path": "src/B/Tool", "dependencies": ["src/A/App"] }, { "path": "src/A/Core", "dependencies": ["src/B/Tool"] }] }""")
            .WithCommit("fix: x", "src/B/Tool/Tool.cs")
            .CreatePlan();

        GetItems(plan).ShouldBe(["src/A/App", "src/A/Core", "src/A/Lib", "src/B/Tool"]);
        plan.Items.Single(item => item.Path == "src/B/Tool").Reasons.Select(reason => reason.Kind).ShouldBe([ReasonKind.Changed]);
        TriggerPlannerTests.EveryChainEndsAtAChange(plan);
    }

    [Fact]
    public void ADeletedItemBelongsToTheOneAboveIt()
    {
        var plan = CreateScenario().WithCommit("feat!: x", "src/A/Gone/src/Gone.cs").CreatePlan();

        GetItems(plan).ShouldBe(["src/A"]);
    }

    [Fact]
    public void AnUnknownRangeAffectsEverything()
    {
        var scenario = CreateScenario().WithCommit("fix: x", "src/B/Tool/Tool.cs");
        scenario.UnknownRange = "the branch is new";

        var plan = scenario.CreatePlan();

        plan.Items.Count.ShouldBe(8);
        plan.Items.ShouldAllBe(item => item.Reasons.Single().Kind == ReasonKind.Everything);
        plan.UnknownRange.ShouldBe("the branch is new");
    }

    private static IEnumerable<string> GetItems(TriggerPlan plan)
    {
        return plan.Items.Select(item => item.Path);
    }

    private static PlanScenario CreateScenario(string configuration = "{}")
    {
        return new PlanScenario(configuration)
            .WithFile("src/A/App/src/App.csproj", Projects.Referencing("../../Lib/src/Lib.csproj"))
            .WithFile("src/A/Lib/src/Lib.csproj", Projects.Referencing("../../Core/src/Core.csproj"))
            .WithFile("src/A/Lib/test/Lib.UnitTests.csproj", Projects.Referencing("../src/Lib.csproj", "../../Testing/src/Testing.csproj"))
            .WithFile("src/A/Core/src/Core.csproj", Projects.Referencing())
            .WithFile("src/A/Core/test/Core.UnitTests.csproj", Projects.Referencing("../src/Core.csproj"))
            .WithFile("src/A/Testing/src/Testing.csproj", Projects.Referencing())
            .WithFile("src/B/Tool/Tool.csproj", Projects.Referencing());
    }
}
