using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Planning;

public class TriggerPlannerTests
{
    private const string CONFIGURATION =
        """
        {
          "repo": { "scripts": { "verify": "x", "preview": "x", "deploy": "x", "publish": "x" } },
          "triggers": {
            "events": {
              "verify": { "stage": 1, "on": [{ "pullRequest": {} }, { "push": { "branches": ["main"] } }] },
              "publish": { "stage": 2, "on": [{ "push": { "branches": ["main"], "commitTypes": ["release"] } }] },
              "nightly": { "stage": 2, "on": [{ "push": { "branches": ["main"], "commitTypes": ["feat", "Fix"] } }] },
              "deploy": { "stage": 3, "on": [{ "push": { "branches": ["main", "release/*"] } }] }
            }
          },
          "items": [
            {
              "path": "src/A",
              "events": {
                "verify": {},
                "publish": {},
                "nightly": { "script": "verify", "runner": "windows-latest", "requires": ["node"] },
                "deploy": { "environment": "prod.A", "secrets": ["TOKEN"] }
              }
            },
            { "path": "src/B/Tool", "events": { "verify": { "on": [{ "pullRequest": { "source": ["feat/**"], "target": ["main"] } }] }, "publish": {} } }
          ]
        }
        """;

    [Fact]
    public void APullRequestStartsTheEventsOfItsAffectedItems()
    {
        var plan = CreateScenario().WithCommit("feat: x", "src/A/Lib/src/Lib.cs").CreatePlan();

        GetEvents(plan).ShouldBe(["1 verify src/A"]);

        var planned = plan.Stages["1"].Single();
        planned.Affected.ShouldBe(["src/A/App", "src/A/Lib"]);
        planned.Reason.ShouldBe("src/A/Lib: src/A/Lib/src/Lib.cs changed in commit1 \"feat: x\" (and 1 more affected item)");
        planned.Environment.ShouldBeEmpty();

        plan.Stages.Keys.ShouldBe(["1", "2", "3"]);
        plan.Skipped.ShouldContain(new SkippedEvent("deploy", "src/A", "it starts on a push to main, release/*", IsAffected: true));
        plan.Skipped.ShouldContain(new SkippedEvent("verify", "src/B/Tool", "nothing in it is affected", IsAffected: false));
        plan.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void APlannedEventHasEverythingTheJobNeeds()
    {
        var scenario = CreateScenario().WithCommit("fix: x", "src/A/Lib/src/Lib.cs");
        scenario.Context = PlanScenario.Push("main");

        var plan = scenario.CreatePlan();

        GetEvents(plan).ShouldBe(["1 verify src/A", "2 nightly src/A", "3 deploy src/A"]);

        var nightly = plan.Stages["2"].Single();
        nightly.Script.ShouldBe("verify");
        nightly.Runner.ShouldBe("windows-latest");
        nightly.Requires.ShouldBe(["node"]);

        var deploy = plan.Stages["3"].Single();
        deploy.Environment.ShouldBe("prod.A");
        deploy.Secrets.ShouldBe(["TOKEN"]);
    }

    [Theory]
    [InlineData("feat/a/b", "main", true)]
    [InlineData("fix/a", "main", false)]
    [InlineData("feat/a", "develop", false)]
    public void BranchesFilterAPullRequest(string source, string target, bool expected)
    {
        var scenario = CreateScenario().WithCommit("feat: x", "src/B/Tool/Tool.cs");
        scenario.Context = PlanScenario.PullRequest(source, target);

        var plan = scenario.CreatePlan();

        GetEvents(plan).Contains("1 verify src/B/Tool").ShouldBe(expected);
    }

    [Theory]
    [InlineData("main", new[] { "1 verify src/A", "3 deploy src/A" })]
    [InlineData("release/1.0", new[] { "3 deploy src/A" })]
    [InlineData("feat/a", new string[0])]
    public void BranchesFilterAPush(string branch, string[] expected)
    {
        var scenario = CreateScenario().WithCommit("chore: x", "src/A/Lib/src/Lib.cs");
        scenario.Context = PlanScenario.Push(branch);

        GetEvents(scenario.CreatePlan()).ShouldBe(expected);
    }

    [Fact]
    public void CommitTypesTakeOnlyTheFilesOfTheirCommits()
    {
        var scenario = CreateScenario()
            .WithCommit("docs: x", "src/A/Lib/src/Lib.cs")
            .WithCommit("feat(ui.admin): y", "src/B/Tool/Tool.cs");
        scenario.Context = PlanScenario.Push("main");

        var plan = scenario.CreatePlan();

        GetEvents(plan).ShouldBe(["1 verify src/A", "3 deploy src/A"]);
        plan.Skipped.ShouldContain(new SkippedEvent("nightly", "src/A", "no commit of the type feat, Fix affects it", IsAffected: true));
    }

    [Fact]
    public void CommitTypesDoNotCountForARevertedChange()
    {
        var scenario = CreateScenario()
            .WithCommit("feat: x", "src/A/Lib/src/Lib.cs")
            .WithCommit("revert: x", "src/A/Lib/src/Lib.cs")
            .WithCommit("chore: y", "src/A/App/src/App.cs");
        scenario.Context = PlanScenario.Push("main");
        scenario.ChangedFiles = ["src/A/App/src/App.cs"];

        GetEvents(scenario.CreatePlan()).ShouldBe(["1 verify src/A", "3 deploy src/A"]);
    }

    [Fact]
    public void ACommitTypeFollowsItsOwnReasons()
    {
        var scenario = CreateScenario()
            .WithCommit("chore: changes the project", "src/A/Lib/src/Lib.csproj")
            .WithCommit("feat: changes the code", "src/A/Lib/src/Lib.cs");
        scenario.Context = PlanScenario.Push("main");

        scenario.CreatePlan().FindEvent("nightly", "src/A").ShouldNotBeNull().Reason.ShouldContain("Lib.cs changed in commit2");
    }

    [Fact]
    public void AReleaseStartsOnlyForWhatItReleases()
    {
        // Tool uses Lib, but a new version of Lib is no release of Tool.
        var scenario = CreateScenario().WithCommit("release: release of A/v.1.2.0", "docs/A/release-notes/1.2.0.md", "src/A/version.json");
        scenario.Context = PlanScenario.Push("main");

        var plan = scenario.CreatePlan();

        var publish = plan.Stages["2"].Single();
        publish.Item.ShouldBe("src/A");
        publish.Affected.ShouldBe(["src/A", "src/A/App", "src/A/Lib"]);
        publish.Reason.ShouldStartWith("src/A: it is released in commit1 \"release: release of A/v.1.2.0\"");
        plan.Skipped.ShouldContain(skipped => skipped.Event == "publish" && skipped.Item == "src/B/Tool");
    }

    [Fact]
    public void ARevertedReleaseDoesNotCount()
    {
        var scenario = CreateScenario()
            .WithCommit("release: release of A/v.1.2.0", "src/A/version.json")
            .WithCommit("revert: release of A", "src/A/version.json");
        scenario.Context = PlanScenario.Push("main");
        scenario.ChangedFiles = [];

        var plan = scenario.CreatePlan();

        GetEvents(plan).ShouldBeEmpty();
        plan.Notes.ShouldContain(note => note.Contains("its changes were taken back", StringComparison.Ordinal));
        plan.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void AReleaseOfAnUnknownItemIsAProblem()
    {
        var scenario = CreateScenario().WithCommit("release: release of X/v.1.2.0", "src/A/version.json");
        scenario.Context = PlanScenario.Push("main");

        scenario.CreatePlan().Problems.Single().ShouldContain("names no item");
    }

    [Theory]
    [InlineData("verify src/A", "1 verify src/A", "src/A")]
    [InlineData("verify src/A/Lib", "1 verify src/A", "src/A/Lib")]
    [InlineData("verify  ./src/A/Lib/", "1 verify src/A", "src/A/Lib")]
    [InlineData("verify src/B", "1 verify src/B/Tool", "src/B/Tool")]
    public void ATrailerStartsAnEventWithoutAChange(string request, string expected, string expectedAffected)
    {
        var plan = CreateScenario().WithCommit($"ci: build\n\nMrepo-Trigger: {request}").CreatePlan();

        GetEvents(plan).ShouldBe([expected]);
        plan.Stages["1"].Single().Affected.ShouldBe([expectedAffected]);
        plan.Stages["1"].Single().Reason.ShouldBe($"{expectedAffected}: it is requested in commit1 \"ci: build\"");
        plan.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void ATrailerForTheRepositoryReachesEveryDeclaration()
    {
        var plan = CreateScenario().WithCommit("ci: build\n\nMrepo-Trigger: verify .").CreatePlan();

        GetEvents(plan).ShouldBe(["1 verify src/A", "1 verify src/B/Tool"]);
    }

    [Fact]
    public void ATrailerReplacesTheCommitTypesButNotTheBranches()
    {
        const string message = "chore: x\n\nMrepo-Trigger: nightly src/A";
        var pullRequest = CreateScenario().WithCommit(message).CreatePlan();

        GetEvents(pullRequest).ShouldBeEmpty();
        pullRequest.Problems.ShouldBeEmpty();
        pullRequest.Skipped.ShouldContain(skipped => skipped.Event == "nightly" && skipped.IsAffected);

        var scenario = CreateScenario().WithCommit(message);
        scenario.Context = PlanScenario.Push("main");
        GetEvents(scenario.CreatePlan()).ShouldBe(["2 nightly src/A"]);
    }

    [Fact]
    public void AnEventWithAnEnvironmentHasToBeRequestedByItsOwnItem()
    {
        var scenario = CreateScenario().WithCommit("ci: x\n\nMrepo-Trigger: deploy src/A/Lib\nMrepo-Trigger: deploy .");
        scenario.Context = PlanScenario.Push("main");

        var plan = scenario.CreatePlan();
        GetEvents(plan).ShouldBeEmpty();
        plan.Problems.Count.ShouldBe(2);
        plan.Problems.ShouldAllBe(problem => problem.EndsWith("the trailer has to name the item that declares it: 'src/A'."));

        scenario = CreateScenario().WithCommit("ci: x\n\nMrepo-Trigger: deploy src/A");
        scenario.Context = PlanScenario.Push("main");
        GetEvents(scenario.CreatePlan()).ShouldBe(["3 deploy src/A"]);
    }

    [Theory]
    [InlineData("verify", "expected is an event and the path of an item")]
    [InlineData("build src/A", "there is no event 'build'")]
    [InlineData("verify src/C", "there is no item 'src/C'")]
    [InlineData("verify ../..", "there is no item '../..'")]
    [InlineData("nightly src/B/Tool", "'src/B/Tool' has no event 'nightly'")]
    public void ATrailerThatCannotBeFollowedIsAProblem(string request, string expected)
    {
        var plan = CreateScenario().WithCommit($"ci: x\n\nMrepo-Trigger: {request}").CreatePlan();

        plan.Problems.Single().ShouldContain(expected);
        GetEvents(plan).ShouldBeEmpty();
    }

    [Fact]
    public void AMisplacedTrailerIsANote()
    {
        var plan = CreateScenario().WithCommit("ci: x\n\nMrepo-Trigger: verify src/A\n\nThe end.").CreatePlan();

        plan.Problems.ShouldBeEmpty();
        plan.Notes.Single().ShouldStartWith("The line 'Mrepo-Trigger: verify src/A' of commit1 \"ci: x\" does not count");
    }

    [Fact]
    public void AnUnknownRangeStartsEverythingButKeepsTheCommitTypes()
    {
        var scenario = CreateScenario().WithCommit("fix: x", "src/B/Tool/Tool.cs").WithCommit("docs: y", "readme.md");
        scenario.Context = PlanScenario.Push("main");
        scenario.UnknownRange = "the branch is new";

        GetEvents(scenario.CreatePlan()).ShouldBe(["1 verify src/A", "3 deploy src/A"]);
    }

    [Fact]
    public void AnUnknownRangeStillReadsTheLastCommit()
    {
        var byType = CreateScenario().WithCommit("fix: x", "src/A/Lib/src/Lib.cs");
        byType.Context = PlanScenario.Push("main");
        byType.UnknownRange = "the branch is new";
        GetEvents(byType.CreatePlan()).ShouldBe(["1 verify src/A", "2 nightly src/A", "3 deploy src/A"]);

        var byTrailer = CreateScenario().WithCommit("docs: x\n\nMrepo-Trigger: nightly src/A", "readme.md");
        byTrailer.Context = PlanScenario.Push("main");
        byTrailer.UnknownRange = "the branch is new";
        GetEvents(byTrailer.CreatePlan()).ShouldBe(["1 verify src/A", "2 nightly src/A", "3 deploy src/A"]);
    }

    [Fact]
    public void AReleaseLeavesOutAnItemWithItsOwnVersion()
    {
        var scenario = CreateScenario()
            .WithFiles("src/A/version.json", "src/A/Lib/version.json")
            .WithCommit("release: release of A/v.1.2.0", "src/A/version.json");
        scenario.Context = PlanScenario.Push("main");

        scenario.CreatePlan().Stages["2"].Single().Affected.ShouldBe(["src/A", "src/A/App"]);
    }

    [Fact]
    public void EachConditionOfAnEventHasItsOwnCommits()
    {
        // The first one does not fit the type of the commit, the second one fits everything.
        var scenario = new PlanScenario(
            """
            {
              "triggers": { "events": { "verify": { "stage": 1, "on": [
                { "push": { "branches": ["main"], "commitTypes": ["feat"] } },
                { "push": { "branches": ["main"], "commitTypes": ["fix"] } }
              ] } } },
              "items": [{ "path": "src/A", "events": { "verify": {} } }]
            }
            """)
            .WithFile("src/A/App/App.csproj", Projects.Referencing())
            .WithCommit("fix: x", "src/A/App/App.cs");
        scenario.Context = PlanScenario.Push("main");

        GetEvents(scenario.CreatePlan()).ShouldBe(["1 verify src/A"]);
    }

    [Fact]
    public void APlanTooLargeForAMatrixIsRefused()
    {
        var scenario = new PlanScenario(
            """
            {
              "triggers": { "events": { "verify": { "stage": 1, "on": [{ "pullRequest": {} }] } } },
              "types": { "dotnet-project": { "events": { "verify": {} } } }
            }
            """)
            .WithFiles(Enumerable.Range(0, TriggerPlanner.MAXIMUM_EVENTS + 1).Select(index => $"src/A/P{index}/P{index}.csproj").ToArray())
            .WithCommit("build: x", "global.json");

        // The empty project files are no XML; that is a note and no reason to fail.
        Should.Throw<TriggerException>(scenario.CreatePlan).Message.ShouldContain("257 events");
    }

    internal static void EveryChainEndsAtAChange(TriggerPlan plan)
    {
        var items = plan.Items.ToDictionary(item => item.Path);

        foreach (var reason in plan.Items.SelectMany(item => item.Reasons))
        {
            var chain = ReasonText.Follow(reason, items).ToList();
            chain[^1].Kind.ShouldNotBe(ReasonKind.Dependency);
            chain.Count.ShouldBeLessThanOrEqualTo(plan.Items.Count);
        }
    }

    private static IEnumerable<string> GetEvents(TriggerPlan plan)
    {
        return plan.Stages.SelectMany(stage => stage.Value.Select(planned => $"{stage.Key} {planned.Event} {planned.Item}"));
    }

    private static PlanScenario CreateScenario()
    {
        return new PlanScenario(CONFIGURATION)
            .WithFile("src/A/App/src/App.csproj", Projects.Referencing("../../Lib/src/Lib.csproj"))
            .WithFile("src/A/Lib/src/Lib.csproj", Projects.Referencing())
            .WithFile("src/B/Tool/Tool.csproj", Projects.Referencing());
    }
}
