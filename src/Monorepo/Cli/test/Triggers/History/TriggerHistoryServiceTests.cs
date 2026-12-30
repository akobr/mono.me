using _42.Monorepo.Cli.Operations;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.History;

public sealed class TriggerHistoryServiceTests : IDisposable
{
    private readonly HistorySandbox _shop = new();

    private GitSandbox Git => _shop.Git;

    public void Dispose()
    {
        _shop.Dispose();
    }

    [Fact]
    public void EveryStepIsThePlanOfItsPush()
    {
        var commits = new List<Commit>
        {
            _shop.CommitShop(),
            _shop.Change("fix: core", "src/Shop/Core/a.cs"),
            _shop.Change("docs: core", "src/Shop/Core/readme.md"),
            _shop.Change("fix: a trailer\n\nMrepo-Trigger: deploy src/Shop/Api\nMrepo-Trigger: nothing src/Shop", "a.txt"),
            Git.Commit("build: no reference", ("src/Shop/Web/Web.csproj", Projects.Referencing())),
            _shop.Change("fix: core again", "src/Shop/Core/a.cs"),
        };

        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: api", "src/Shop/Api/a.cs");
        _shop.Change("feat: web", "src/Shop/Web/a.cs");
        Git.Checkout("main");
        commits.Add(_shop.MergeInto("feat/a"));

        var steps = _shop.Replay($"{commits[0].Sha}..main").Steps.Reverse().ToList();

        steps.Count.ShouldBe(commits.Count - 1);

        for (var index = 0; index < steps.Count; index++)
        {
            Git.Repository.Reset(ResetMode.Hard, commits[index + 1]);
            var plan = _shop.CreatePlan(GitHubRun.Push(commits[index].Sha, commits[index + 1].Sha));

            TriggerPlanSerializer.Serialize(steps[index].Plan!).ShouldBe(TriggerPlanSerializer.Serialize(plan));
        }
    }

    [Fact]
    public void AsOne_IsThePlanOfOnePush()
    {
        var first = _shop.CommitShop();
        _shop.Change("fix: core", "src/Shop/Core/a.cs");
        _shop.Change("fix: api", "src/Shop/Api/a.cs");
        var last = Git.Commit("revert: api", ("src/Shop/Api/a.cs", null));

        var step = _shop.Replay(new HistoryRequest { Range = $"{first.Sha}..main", AsOne = true }).Steps.Single();

        // The change of the API was taken back, so only the commits one by one would deploy it.
        step.ChangedFiles.ShouldBe(["src/Shop/Core/a.cs"]);
        step.Commits.Count.ShouldBe(3);
        step.Started.Select(started => started.Planned.Event).ShouldBe(["verify"]);
        TriggerPlanSerializer.Serialize(step.Plan!).ShouldBe(TriggerPlanSerializer.Serialize(_shop.CreatePlan(GitHubRun.Push(first.Sha, last.Sha))));
    }

    [Fact]
    public void AsOne_IsThePlanOfOnePullRequest()
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: core", "src/Shop/Core/a.cs");
        _shop.Change("feat: api", "src/Shop/Api/a.cs");

        var history = _shop.Replay(new HistoryRequest { Kind = TriggerKind.PullRequest, AsOne = true });

        // The local plan is the same one, but only a preview.
        var plan = _shop.CreatePlan();
        plan.Context.Local.ShouldBeTrue();
        TriggerPlanSerializer.Serialize(history.Steps.Single().Plan!)
            .ShouldBe(TriggerPlanSerializer.Serialize(plan with { Context = plan.Context with { Local = false } }));
    }

    [Theory]
    [InlineData(TriggerKind.Push, "A real push would be a forced one")]
    [InlineData(TriggerKind.PullRequest, "A real pull request is planned with them merged")]
    public void AsOne_SaysWhenTheRealPlanCanDiffer(TriggerKind kind, string expected)
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: api", "src/Shop/Api/a.cs");
        Git.Checkout("main");
        _shop.Change("fix: main", "src/Shop/Web/a.cs");

        var history = _shop.Replay(new HistoryRequest { Range = "main..feat/a", Kind = kind, AsOne = true });

        history.Notes.Single().ShouldBe($"'main' has commits that 'feat/a' does not have. {expected}, {(kind is TriggerKind.Push ? "which can start everything" : "so it can start something else")}.");
        history.Steps.Single().ChangedFiles.ShouldBe(["src/Shop/Api/a.cs"]);
    }

    [Fact]
    public void AsOne_WithTheFirstCommit_StartsEverything()
    {
        _shop.CommitShop();
        _shop.Change("fix: api", "src/Shop/Api/a.cs");

        var history = _shop.Replay(new HistoryRequest { AsOne = true });

        history.From.ShouldBeNull();
        history.Notes.ShouldContain("Without a commit to compare with, only the message of the last of the 2 commits counts.");
        var step = history.Steps.Single();
        step.Plan!.UnknownRange.ShouldBe("there is no commit before the first one");
        step.ChangedFiles.Count.ShouldBe(5);
        step.Commits.Single().Subject.ShouldBe("fix: api");
    }

    [Fact]
    public void AsOne_OfTheLastCommits_ComparesWithTheOneBeforeThem()
    {
        var first = _shop.CommitShop();
        _shop.AddEmptyCommits(HistorySelection.DEFAULT_COUNT);

        var step = _shop.Replay(new HistoryRequest { AsOne = true }).Steps.Single();

        step.Base.ShouldBe(first.Sha);
        step.Commits.Count.ShouldBe(HistorySelection.DEFAULT_COUNT);
    }

    [Fact]
    public void AsOne_WithoutACommonCommit_StartsEverything()
    {
        _shop.CommitShop();
        Git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/orphan");
        _shop.CommitShop();

        _shop.Replay(new HistoryRequest { Range = "main..orphan", AsOne = true }).Steps.Single().Plan!
            .UnknownRange.ShouldBe("'main' and 'orphan' have no commit in common");
    }

    [Fact]
    public void AsOne_OfNothing_HasNoStep()
    {
        _shop.CommitShop();

        _shop.Replay(new HistoryRequest { Range = "main..main", AsOne = true }).Steps.ShouldBeEmpty();
    }

    [Fact]
    public void ACommitThatCannotBePlannedDoesNotStopTheReplay()
    {
        var first = Git.Commit("no configuration", ("a.txt", "1"));
        _shop.CommitShop();
        Git.Commit("broken", ("mrepo.json", "{"));
        Git.Commit("refused", ("mrepo.json", """{ "items": [{ "path": "src/Shop", "events": { "nothing": {} } }] }"""));
        Git.Commit("deleted", ("mrepo.json", null));
        Git.Commit("back", ("mrepo.json", HistorySandbox.CONFIGURATION));
        _shop.Change("fix: api", "src/Shop/Api/a.cs");

        var history = _shop.Replay($"{first.Sha}..main");

        history.Steps.Select(step => (step.HeadCommit.Subject, step.Errors.Count, step.Plan is null)).ShouldBe(
        [
            ("fix: api", 0, false),
            ("back", 0, false),
            ("deleted", 1, true),
            ("refused", 1, true),
            ("broken", 1, true),
            ("feat: open the shop", 0, false),
        ]);

        history.Steps[2].Errors[0].ShouldEndWith("has no mrepo.json.");
        history.Steps[2].ChangedFiles.ShouldBe(["mrepo.json"]);
        history.Unplanned.ShouldBe(3);
    }

    [Theory]
    [InlineData(TriggerKind.Push, null, "verify deploy")]
    [InlineData(TriggerKind.Push, "release/1", "verify")]
    [InlineData(TriggerKind.PullRequest, null, "verify")]
    public void TheKindAndTheBranchDecideWhatStarts(TriggerKind kind, string? branch, string expected)
    {
        _shop.CommitShop();
        _shop.Change("fix: api", "src/Shop/Api/a.cs");

        var step = _shop.Replay(new HistoryRequest { Range = "main~1..main", Kind = kind, Branch = branch }).Steps.Single();

        string.Join(' ', step.Started.Select(started => started.Planned.Event)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("main..feat/a", null, "feat/a")]
    [InlineData("main..origin/feat/a", null, "feat/a")]
    [InlineData("main..", null, "feat/a")]
    [InlineData(null, null, "feat/a")]
    [InlineData("main..feat/a~0", null, null)]
    [InlineData("main~0..main", null, null)]
    [InlineData("main..feat/a", "fix/b", "fix/b")]
    [InlineData("main..feat/a", "main", "main")]
    public void TheSourceIsTheBranchAtTheEndOfTheRange(string? range, string? source, string? expected)
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        var head = _shop.Change("feat: api", "src/Shop/Api/a.cs");
        Git.Repository.Network.Remotes.Add("origin", "https://example.com/repository.git");
        Git.Repository.Refs.Add("refs/remotes/origin/feat/a", head.Id);

        var history = _shop.Replay(new HistoryRequest { Range = range, Kind = TriggerKind.PullRequest, Source = source });

        history.Context.ShouldBe(new PlanContext(TriggerKind.PullRequest) { Source = expected, Target = "main" });
        history.Notes.Any(note => note.StartsWith("The source branch is not known")).ShouldBe(expected is null);
    }

    [Theory]
    [InlineData("src/Shop/Core", null, "core")]
    [InlineData("src/Shop/Web", null, "core")]
    [InlineData("src/Shop/Api", null, "trailer api")]
    [InlineData("src/Shop", null, "trailer api core")]
    [InlineData(".", null, "trailer api core docs")]
    [InlineData(null, "deploy", "trailer api")]
    [InlineData(null, "verify", "api core")]
    [InlineData("src/Shop/Api", "deploy", "trailer api")]
    [InlineData("src/Shop/Web", "deploy", "")]
    [InlineData("src/Shop/Web", "verify", "api core")]
    [InlineData("src/Shop", "deploy", "trailer api")]
    public void AFilterKeepsWhatFits(string? item, string? eventName, string expected)
    {
        var first = _shop.CommitShop();
        _shop.Change("docs", "docs/a.txt");
        _shop.Change("core", "src/Shop/Core/a.cs");
        _shop.Change("api", "src/Shop/Api/a.cs");
        _shop.Change("trailer\n\nMrepo-Trigger: deploy src/Shop/Api", "src/Shop/readme.md");
        Git.Commit("broken", ("mrepo.json", "{"));

        var history = _shop.Replay(new HistoryRequest { Range = $"{first.Sha}..main", Filter = new HistoryFilter { Item = item, Event = eventName } });

        string.Join(' ', history.Steps.Select(step => step.HeadCommit.Subject)).ShouldBe(expected);
        (history.Replayed, history.Unplanned).ShouldBe((5, 1));
        history.Notes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("src/Shop/Wbe", "verify", "No commit of the range has the item 'src/Shop/Wbe'.")]
    [InlineData("src/Shop/Web", "verfy", "No commit of the range declares the event 'verfy'.")]
    [InlineData("src/Shop/Web", "verify", null)]
    public void AnUnknownNameIsSaid(string item, string eventName, string? expected)
    {
        _shop.CommitShop();
        _shop.Change("docs", "a.txt");

        var history = _shop.Replay(new HistoryRequest { Range = "main~1..main", Filter = new HistoryFilter { Item = item, Event = eventName } });

        history.Steps.ShouldBeEmpty();
        history.Notes.ShouldBe(expected is null ? [] : [expected]);
    }

    [Fact]
    public void ANameThatOnlyAnUnplannedCommitCanHaveIsNotDenied()
    {
        _shop.CommitShop();
        _shop.Change("docs", "a.txt");
        Git.Commit("feat: new", ("src/Shop/New/New.csproj", Projects.Referencing()), ("mrepo.json", "{"));

        var history = _shop.Replay(new HistoryRequest { Range = "main~2..main", Filter = new HistoryFilter { Item = "src/Shop/New", Event = "publish" } });

        history.Notes.ShouldBe(
        [
            "No commit of the range that can be planned has the item 'src/Shop/New'.",
            "No commit of the range that can be planned declares the event 'publish'.",
        ]);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("origin/main")]
    [InlineData("refs/heads/main")]
    [InlineData("refs/remotes/origin/main")]
    public void ABranchCanHaveItsLongName(string name)
    {
        _shop.CommitShop();
        Git.Repository.Network.Remotes.Add("origin", "https://example.com/repository.git");
        Git.Repository.Refs.Add("refs/remotes/origin/main", Git.Head.Id);
        _shop.Change("feat: api", "src/Shop/Api/a.cs");

        var push = _shop.Replay(new HistoryRequest { Range = "main~1..main", Branch = name });
        var pullRequest = _shop.Replay(new HistoryRequest { Range = "main~1..main", Kind = TriggerKind.PullRequest, Target = name, Source = $"gone/{name}" });

        push.Context.Branch.ShouldBe("main");
        push.Steps.Single().Started.Select(started => started.Planned.Event).ShouldBe(["verify", "deploy"]);
        pullRequest.Context.ShouldBe(new PlanContext(TriggerKind.PullRequest) { Source = $"gone/{name}", Target = "main" });
    }

    [Fact]
    public void NothingOfTheRepositoryChanges()
    {
        _shop.CommitShop();
        _shop.Change("fix: api", "src/Shop/Api/a.cs");
        var file = Path.Combine(Git.Path, "src", "Shop", "Api", "a.cs");
        File.WriteAllText(file, "uncommitted");
        File.WriteAllText(Path.Combine(Git.Path, "mrepo.json"), "broken");
        File.WriteAllText(Path.Combine(Git.Path, "new.txt"), "new");
        var before = GetState();

        var history = _shop.Replay();

        history.Steps.Count.ShouldBe(2);
        history.Unplanned.ShouldBe(0);
        history.Notes.ShouldHaveSingleItem();
        GetState().ShouldBe(before);

        // The index too, which even 'git status' writes again.
        string GetState()
        {
            return string.Join('\n', Directory
                .EnumerateFiles(Git.Path, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(path => $"{path} {File.GetLastWriteTimeUtc(path):O} {Convert.ToHexString(File.ReadAllBytes(path))}"));
        }
    }

    [Fact]
    public void ACommitHasBothItsDates()
    {
        _shop.CommitShop();
        var author = new Signature("Ann", "ann@example.com", new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.FromHours(1)));
        var committer = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 2, 3, 8, 0, 0, TimeSpan.FromHours(-5)));
        var commit = Git.Repository.Commit("feat(shop): x", author, committer, new CommitOptions { AllowEmptyCommit = true });

        _shop.Replay("main~1..main").Steps.Single().Commits.Single()
            .ShouldBe(new HistoryCommit(commit.Sha, "feat(shop): x", "Ann", author.When, committer.When) { Type = "feat" });
    }

    [Theory]
    [InlineData("1767268800 +1459", "1767268800 +0000")]
    [InlineData("1767268800 +0000", "253402300800 +0000")]
    public void ADateThatCannotBeReadDoesNotStopTheReplay(string written, string committed)
    {
        var first = _shop.CommitShop();
        var text = $"tree {first.Tree.Sha}\nparent {first.Sha}\nauthor Ann <a@example.com> {written}\ncommitter Bob <b@example.com> {committed}\n\nfix: far away\n";
        var id = Git.Repository.ObjectDatabase.Write<Commit>(System.Text.Encoding.UTF8.GetBytes(text));
        Git.Repository.Refs.UpdateTarget("refs/heads/main", id.Sha);

        var step = _shop.Replay("main~1..main").Steps.Single();

        step.Commits.Single().ShouldBe(new HistoryCommit(id.Sha, "fix: far away", "unknown", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch) { Type = "fix" });
        step.Notes.ShouldBe([$"The author and the dates of {id.Sha[..7]} cannot be read."]);
        step.Plan.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("mrepo.json", "{ \"items\": [{ \"path\": \"\\ud800\" }] }", true)]
    [InlineData("src/Shop/Web/package.json", "{ \"dependencies\": { \"a\": \"\\ud800\" } }", false)]
    public void HalfOfACharacterDoesNotStopTheReplay(string file, string text, bool isError)
    {
        _shop.CommitShop();
        Git.Commit("fix: broken", (file, text));
        Git.Commit("fix: right", (file, file == "mrepo.json" ? HistorySandbox.CONFIGURATION : "{}"));

        var steps = _shop.Replay("main~2..main").Steps;

        steps[0].Errors.ShouldBeEmpty();

        if (isError)
        {
            steps[1].Errors.Single().ShouldStartWith("mrepo.json is no valid JSON: ");
            steps[1].Plan.ShouldBeNull();
        }
        else
        {
            steps[1].Errors.ShouldBeEmpty();
            steps[1].Plan.ShouldNotBeNull().Notes.Single().ShouldStartWith("src/Shop/Web/package.json cannot be read, so its dependencies are unknown: ");
        }
    }

    [Fact]
    public void ADefectAtOneCommitDoesNotStopTheReplay()
    {
        _shop.CommitShop();
        _shop.Change("fix: odd", "src/Shop/Core/odd.cs");
        Git.Commit("fix: right", ("src/Shop/Core/odd.cs", null));
        var defect = new InvalidOperationException("no such thing");
        var provider = new Mock<IDependencyProvider>();
        provider
            .Setup(dependencies => dependencies.AddDependencies(It.Is<DependencySource>(source => source.Snapshot.Files.Contains("src/Shop/Core/odd.cs")), It.IsAny<DependencyGraph>()))
            .Throws(defect);

        var history = _shop.CreateHistoryService(null, provider.Object).Replay(new HistoryRequest());

        history.Unplanned.ShouldBe(1);
        history.Steps.Select(step => step.Plan is not null).ShouldBe([true, false, true]);
        history.Steps[1].Errors.ShouldBe(["mrepo itself failed at this commit, please report it with the log of mrepo: InvalidOperationException: no such thing"]);
        _shop.Logger.Invocations.Single().Arguments.ShouldContain(defect);
    }

    [Fact]
    public void AFileCanHaveABackslash()
    {
        // Git on Windows refuses to check such a name out, so this commit never sees the working tree.
        var first = _shop.CommitShop();
        var database = Git.Repository.ObjectDatabase;
        var tree = TreeDefinition.From(first).Add("src/Shop/Core/Core.csproj", first["src/Shop/Core/Core.csproj"].Target as Blob, Mode.NonExecutableFile);
        var folder = database.CreateTree(new TreeDefinition().Add("\\x", (Blob)first["mrepo.json"].Target, Mode.NonExecutableFile));
        var odd = database.CreateCommit(first.Author, first.Author, "fix: odd", database.CreateTree(tree.Add("src/Shop/Odd", folder)), [first], prettifyMessage: false);
        Git.Repository.Refs.UpdateTarget("refs/heads/main", odd.Sha);

        var step = _shop.Replay("main~1..main").Steps.Single();

        step.Errors.ShouldBeEmpty();
        step.ChangedFiles.ShouldBe(["src/Shop/Odd//x"]);
        step.Plan.ShouldNotBeNull().Items.Select(item => item.Path).ShouldBe(["src/Shop/Odd"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItCanBeStopped(bool asOne)
    {
        _shop.CommitShop();
        _shop.AddEmptyCommits(2);
        using var stopping = new CancellationTokenSource();
        var detector = new Mock<IChangeDetector>();
        detector
            .Setup(changeDetector => changeDetector.Detect(It.IsAny<IRepository>(), It.IsAny<CommitRange>(), stopping.Token))
            .Callback(stopping.Cancel)
            .Returns((IRepository repository, CommitRange range, CancellationToken _) => new ChangeDetector().Detect(repository, range));

        // Also in the last step, so that nobody gets a file of a command that was stopped.
        Should.Throw<OperationCanceledException>(() => _shop.CreateHistoryService(detector.Object).Replay(new HistoryRequest { AsOne = asOne }, stopping.Token));

        detector.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public void NeighboursShareTheListOfItems()
    {
        _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");
        Git.Commit("feat: another one", ("src/Shop/New/New.csproj", Projects.Referencing()));

        var steps = _shop.Replay().Steps;

        steps.Select(step => step.AllItems.Count).ShouldBe([6, 5, 5]);
        steps[1].AllItems.ShouldBeSameAs(steps[2].AllItems);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMissingObjectIsAnError(bool isPartialClone)
    {
        // As in a clone with '--filter=blob:none', which has only the files of the checked-out commit.
        var first = _shop.CommitShop();
        Git.Commit("build: other", ("mrepo.json", HistorySandbox.CONFIGURATION + " "));
        var id = first["mrepo.json"].Target.Sha;
        var file = Path.Combine(Git.Path, ".git", "objects", id[..2], id[2..]);
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);
        Git.Repository.Config.Set("remote.origin.promisor", isPartialClone);

        var message = Should.Throw<TriggerException>(() => _shop.Replay()).Message;

        message.ShouldStartWith($"The git repository cannot be read: The object {id} is missing.");
        message.EndsWith("Get them with 'git fetch --refetch --no-filter'.").ShouldBe(isPartialClone);

        Git.Repository.Reset(ResetMode.Soft, first);
        Should.Throw<TriggerException>(() => _shop.CreatePlan(GitHubRun.Push(new string('0', 40), first.Sha))).Message
            .ShouldBe($"The git repository cannot be read: The object {id} is missing.");
    }

    [Fact]
    public void ARepositoryThatCannotBeReadIsAnError()
    {
        _shop.CommitShop();
        var changes = new Mock<IChangeDetector>();
        changes.Setup(detector => detector.Detect(It.IsAny<IRepository>(), It.IsAny<CommitRange>(), It.IsAny<CancellationToken>())).Throws(new NotFoundException("no object"));
        var repositories = new Mock<IGitRepositoryService>();
        repositories.Setup(service => service.DiscoverRepository()).Returns(() => new Repository(Git.Path));
        var service = new TriggerHistoryService(repositories.Object, changes.Object, [], _shop.Logger.Object);

        Should.Throw<TriggerException>(() => service.Replay(new HistoryRequest())).Message.ShouldBe("The git repository cannot be read: no object. 'git fsck' finds what is wrong with it.");

        // A clone with '--filter' has this in its configuration.
        Git.Repository.Config.Set("remote.origin.promisor", true);
        Should.Throw<TriggerException>(() => service.Replay(new HistoryRequest())).Message.ShouldEndWith("Get them with 'git fetch --refetch --no-filter'.");
    }
}
