using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers;

public sealed class TriggerPlanServiceTests : IDisposable
{
    private const string CONFIGURATION =
        """
        {
          "triggers": { "events": { "verify": { "stage": 1, "on": [{ "pullRequest": {} }, { "push": {} }] } } },
          "items": [{ "path": "src/A", "scripts": { "verify": "x" }, "events": { "verify": {} } }]
        }
        """;

    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
    }

    [Fact]
    public void ThePlanOfARepository()
    {
        var before = _git.Commit(
            "first",
            ("mrepo.json", CONFIGURATION),
            ("src/A/App/App.csproj", Projects.Referencing("../Lib/Lib.csproj")),
            ("src/A/Lib/Lib.csproj", Projects.Referencing()));
        _git.Checkout("feat/a", isNew: true);
        var head = _git.Commit("feat: x", ("src/A/Lib/Lib.cs", "x"));

        var plan = CreateService().CreatePlan(TriggerContextSource.Auto, null);

        TriggerPlanSerializer.Serialize(plan).ReplaceLineEndings("\n").ShouldBe(
            $$"""
            {
              "schema": 1,
              "context": {
                "kind": "pullRequest",
                "source": "feat/a",
                "target": "main",
                "local": true
              },
              "base": "{{before.Sha}}",
              "head": "{{head.Sha}}",
              "commits": [
                {
                  "id": "{{head.Sha}}",
                  "subject": "feat: x"
                }
              ],
              "changedFiles": [
                "src/A/Lib/Lib.cs"
              ],
              "ignoredFiles": [],
              "items": [
                {
                  "path": "src/A/App",
                  "reasons": [
                    {
                      "kind": "dependency",
                      "via": "src/A/Lib",
                      "from": "src/A/App/App.csproj"
                    }
                  ]
                },
                {
                  "path": "src/A/Lib",
                  "reasons": [
                    {
                      "kind": "changed",
                      "file": "src/A/Lib/Lib.cs",
                      "commit": "{{head.Sha}}"
                    }
                  ]
                }
              ],
              "stages": {
                "1": [
                  {
                    "event": "verify",
                    "item": "src/A",
                    "script": "verify",
                    "runner": "ubuntu-latest",
                    "environment": "",
                    "requires": [
                      "dotnet"
                    ],
                    "secrets": [],
                    "affected": [
                      "src/A/App",
                      "src/A/Lib"
                    ],
                    "reason": "src/A/Lib: src/A/Lib/Lib.cs changed in {{head.Sha[..7]}} \"feat: x\" (and 1 more affected item)"
                  }
                ],
                "2": [],
                "3": []
              },
              "skipped": [],
              "problems": [],
              "notes": []
            }
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ThePlanOfAWorkflowRun()
    {
        var before = _git.Commit("first", ("mrepo.json", CONFIGURATION), ("src/A/App/App.csproj", Projects.Referencing()));
        var head = _git.Commit("feat: x", ("src/A/App/App.cs", "x"));

        var plan = CreateService(GitHubRun.Push(before.Sha, head.Sha)).CreatePlan(TriggerContextSource.Auto, null);

        plan.Context.ShouldBe(new PlanContext(TriggerKind.Push) { Branch = "main" });
        plan.FindEvent("verify", "src/A").ShouldNotBeNull();
    }

    [Fact]
    public void TheWorkingTreeDoesNotCount()
    {
        _git.Commit("first", ("mrepo.json", CONFIGURATION), ("src/A/App/App.csproj", Projects.Referencing()));
        _git.Checkout("feat/a", isNew: true);
        _git.Commit("feat: x", ("src/A/App/App.cs", "x"));
        File.WriteAllText(Path.Combine(_git.Path, "mrepo.json"), "broken");
        File.WriteAllText(Path.Combine(_git.Path, "src", "A", "New.cs"), "x");

        var plan = CreateService().CreatePlan(TriggerContextSource.Local, null);

        plan.ChangedFiles.ShouldBe(["src/A/App/App.cs"]);
        plan.Notes.Single().ShouldStartWith("There are uncommitted changes.");
    }

    [Theory]
    [InlineData("""{ "items": [{ "path": "src/A", "dependencies": ["src/X"], "events": { "verify": {} } }], "triggers": { "events": { "verify": { "stage": 1, "on": [{ "push": {} }] } } } }""", 2)]
    [InlineData("{", 1)]
    [InlineData(null, 1)]
    public void AWrongConfigurationHasNoPlan(string? configuration, int expectedMessages)
    {
        _git.Commit("first", ("src/A/App/App.csproj", Projects.Referencing()), ("other.txt", "x"));
        _git.Commit("second", configuration is null ? [] : [("mrepo.json", configuration)]);

        var exception = Should.Throw<TriggerException>(() => CreateService().CreatePlan(TriggerContextSource.Local, null));

        exception.Messages.Count.ShouldBe(expectedMessages);
        exception.Messages.ShouldAllBe(message => message.Contains("mrepo.json"));
    }

    [Fact]
    public void APlanOfAnotherCommitIsRefused()
    {
        _git.Commit("first", ("mrepo.json", CONFIGURATION), ("src/A/App/App.csproj", Projects.Referencing()));
        var service = CreateService();
        var plan = service.CreatePlan(TriggerContextSource.Local, null);

        service.EnsureCurrent(plan);
        _git.Commit("second", ("a.txt", "x"));

        Should.Throw<TriggerException>(() => service.EnsureCurrent(plan)).Message.ShouldContain(plan.Head);
    }

    [Fact]
    public void AFolderWithoutARepositoryIsAnError()
    {
        var repositoryService = new Mock<IGitRepositoryService>();
        repositoryService.Setup(service => service.BuildRepository()).Throws(new RepositoryNotFoundException("no repository"));

        Should.Throw<TriggerException>(() => CreateService(repositoryService: repositoryService.Object).CreatePlan(TriggerContextSource.Local, null))
            .Message.ShouldBe("The git repository cannot be read: no repository");
    }

    private TriggerPlanService CreateService(GitHubRun? run = null, IGitRepositoryService? repositoryService = null)
    {
        if (repositoryService is null)
        {
            var mock = new Mock<IGitRepositoryService>();
            mock.Setup(service => service.BuildRepository()).Returns(() => new Repository(_git.Path));
            repositoryService = mock.Object;
        }

        // Without a run, nothing of a real job of GitHub Actions reaches the test.
        return new TriggerPlanService(
            repositoryService,
            (IProcessEnvironment?)run ?? Mock.Of<IProcessEnvironment>(),
            (run ?? GitHubRun.Other("none", string.Empty)).CreateProvider(),
            new LocalContextProvider(),
            new ChangeDetector(),
            [new MsBuildDependencyProvider(), new NpmDependencyProvider(), new ManualDependencyProvider()]);
    }
}
