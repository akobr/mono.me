using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using LibGit2Sharp;
using Microsoft.Extensions.Logging;
using Moq;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// A real git repository whose commits are replayed. Its shop has the projects <c>Web</c>, which uses <c>Core</c>, and <c>Api</c>.
/// </summary>
internal sealed class HistorySandbox : IDisposable
{
    /// <summary>
    /// The shop is verified on every trigger; <c>Api</c> is deployed on a push to <c>main</c>.
    /// </summary>
    public const string CONFIGURATION =
        """
        {
          "triggers": {
            "events": {
              "verify": { "stage": 1, "on": [{ "pullRequest": {} }, { "push": {} }] },
              "deploy": { "stage": 2, "on": [{ "push": { "branches": ["main"] } }] }
            },
            "ignore": ["**/*.md"]
          },
          "items": [
            { "path": "src/Shop", "scripts": { "verify": "x" }, "events": { "verify": {} } },
            { "path": "src/Shop/Api", "scripts": { "deploy": "x" }, "events": { "deploy": { "environment": "production" } } }
          ]
        }
        """;

    private static readonly IDependencyProvider[] DependencyProviders =
        [new MsBuildDependencyProvider(), new NpmDependencyProvider(), new ManualDependencyProvider()];

    public GitSandbox Git { get; } = new();

    public Mock<ILogger<TriggerHistoryService>> Logger { get; } = new();

    public void Dispose()
    {
        Git.Dispose();
    }

    /// <summary>
    /// Creates the first commit, with all projects and <c>mrepo.json</c>.
    /// </summary>
    public Commit CommitShop(string configuration = CONFIGURATION)
    {
        return Git.Commit(
            "feat: open the shop",
            ("mrepo.json", configuration),
            ("src/Shop/Web/Web.csproj", Projects.Referencing("../Core/Core.csproj")),
            ("src/Shop/Core/Core.csproj", Projects.Referencing()),
            ("src/Shop/Api/Api.csproj", Projects.Referencing()));
    }

    public Commit Change(string message, params string[] files)
    {
        return Git.Commit(message, files.Select(file => (file, (string?)$"{message} {file}")).ToArray());
    }

    /// <summary>
    /// Adds many commits without a change, faster than through the working tree.
    /// </summary>
    public void AddEmptyCommits(int count)
    {
        var head = Git.Head;
        var signature = new Signature("Test", "test@example.com", new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));

        for (var number = 1; number <= count; number++)
        {
            head = Git.Repository.ObjectDatabase.CreateCommit(signature, signature, $"fix: {number}", head.Tree, [head], prettifyMessage: false);
        }

        Git.Repository.Reset(ResetMode.Soft, head);
    }

    /// <summary>
    /// Merges a branch into the checked-out one, always with a merge commit.
    /// </summary>
    public Commit MergeInto(string source)
    {
        var merged = Git.Merge(source, Git.Repository.Head.FriendlyName);
        Git.Repository.Reset(ResetMode.Hard, merged);
        return merged;
    }

    public TriggerHistory Replay(string? range = null)
    {
        return Replay(new HistoryRequest { Range = range });
    }

    public TriggerHistory Replay(HistoryRequest request)
    {
        return CreateHistoryService().Replay(request);
    }

    /// <summary>
    /// Creates the plan of the checked-out commit, as a job of GitHub Actions or a local run does.
    /// </summary>
    public TriggerPlan CreatePlan(GitHubRun? run = null, string? baseRevision = null)
    {
        return new TriggerPlanService(
                CreateRepositoryService(),
                (IProcessEnvironment?)run ?? Mock.Of<IProcessEnvironment>(),
                (run ?? GitHubRun.Other("none", string.Empty)).CreateProvider(),
                new LocalContextProvider(),
                new ChangeDetector(),
                DependencyProviders)
            .CreatePlan(TriggerContextSource.Auto, baseRevision);
    }

    public TriggerHistoryService CreateHistoryService(IChangeDetector? changeDetector = null, params IDependencyProvider[] otherProviders)
    {
        return new TriggerHistoryService(CreateRepositoryService(), changeDetector ?? new ChangeDetector(), [.. DependencyProviders, .. otherProviders], Logger.Object);
    }

    private IGitRepositoryService CreateRepositoryService()
    {
        var service = new Mock<IGitRepositoryService>();
        service.Setup(repositories => repositories.BuildRepository()).Returns(() => new Repository(Git.Path));
        service.Setup(repositories => repositories.DiscoverRepository()).Returns(() => new Repository(Git.Path));
        return service.Object;
    }
}
