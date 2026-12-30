using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Output;

public sealed class TriggerHistoryWriterTests : IDisposable
{
    private readonly HistorySandbox _shop = new();

    public void Dispose()
    {
        _shop.Dispose();
    }

    [Fact]
    public void TheWholeText()
    {
        var first = _shop.CommitShop();
        var core = _shop.Change("fix: round the total", "src/Shop/Core/Total.cs");
        var docs = _shop.Change("docs: describe the cart", "docs/cart.md", "src/Shop/Web/readme.md");
        var broken = _shop.Git.Commit("build: break it", ("mrepo.json", "{"));
        var api = _shop.Git.Commit("feat: an API\n\nMrepo-Trigger: nothing src/Shop", ("mrepo.json", HistorySandbox.CONFIGURATION), ("src/Shop/Api/a.cs", "1"));

        var history = _shop.Replay(new HistoryRequest { Range = $"{first.Sha}..main", Branch = "develop" });

        GetText(history).ShouldBe(
            $"""
            Replayed as pushes to 'develop', commit by commit. This is what should have started, not what really ran.
            Commits {Short(first)}..{Short(api)}: 4 commits, 2 started something. 1 commit cannot be planned.

            {Short(api)}  2026-01-01 12:05  feat: an API
              2 changed files, 5 affected items: ., src/Shop, src/Shop/Api and 2 more
              verify src/Shop
                src/Shop: every item uses mrepo.json, which changed in {Short(api)} "feat: an API" (and 3 more affected items)
              not started: deploy src/Shop/Api: it starts on a push to main
              Problem: The trailer 'Mrepo-Trigger: nothing src/Shop' of {Short(api)} "feat: an API" cannot be followed: there is no event 'nothing'.

            {Short(broken)}  2026-01-01 12:04  build: break it
              1 changed file
              It cannot be planned:
                {history.Steps[1].Errors.Single()}

            {Short(docs)}  2026-01-01 12:03  docs: describe the cart
              2 changed files, no affected item
              No event starts.

            {Short(core)}  2026-01-01 12:02  fix: round the total
              1 changed file, 2 affected items: src/Shop/Core, src/Shop/Web
              verify src/Shop
                src/Shop/Core: src/Shop/Core/Total.cs changed in {Short(core)} "fix: round the total" (and 1 more affected item)
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AnItemThatSomebodyAsksForHasItsReason()
    {
        _shop.CommitShop();
        var core = _shop.Change("fix: round the total", "src/Shop/Core/Total.cs");
        var history = _shop.Replay(new HistoryRequest { Range = "main~1..main", Filter = new HistoryFilter { Item = "src/Shop/Web" } });

        GetText(history).ShouldEndWith(
            $"""
              1 changed file, 2 affected items
              affected: src/Shop/Web: src/Shop/Web/Web.csproj uses src/Shop/Core; src/Shop/Core/Total.cs changed in {Short(core)} "fix: round the total"
              verify src/Shop
                src/Shop/Core: src/Shop/Core/Total.cs changed in {Short(core)} "fix: round the total" (and 1 more affected item)
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void WithReasons_AStepIsItsWholePlan()
    {
        var first = _shop.CommitShop();
        _shop.Change("fix: round the total", "src/Shop/Core/Total.cs", "src/Shop/readme.md");
        var plan = _shop.CreatePlan(GitHubRun.Push(first.Sha, _shop.Git.Head.Sha));

        // Only the title is another one.
        var expected = TriggerPlanWriter.CreateText(plan, true).Skip(2).Select(line => line.Length > 0 ? $"  {line}" : line);

        GetText(_shop.Replay("main~1..main"), withReasons: true).Split('\n').Skip(5).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null, null, "Commits {0}..{1}: 2 commits, 1 started something.")]
    [InlineData("src/Shop", null, "Commits {0}..{1}: 2 commits, 1 affected 'src/Shop'.")]
    [InlineData(null, "deploy", "Commits {0}..{1}: 2 commits, none started 'deploy'.")]
    [InlineData("src/Shop/Web", "verify", "Commits {0}..{1}: 2 commits, 1 started 'verify' for 'src/Shop/Web'.")]
    public void TheRangeSaysWhatItsFilterIs(string? item, string? eventName, string expected)
    {
        var first = _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");
        var last = _shop.Change("fix: 2", "a.txt");

        var history = _shop.Replay(new HistoryRequest { Range = $"{first.Sha}..main", Filter = new HistoryFilter { Item = item, Event = eventName } });

        TriggerHistoryWriter.DescribeRange(history).ShouldBe(string.Format(expected, Short(first), Short(last)));
    }

    [Theory]
    [InlineData(TriggerKind.Push, false, null, "Replayed as pushes to 'main', commit by commit.")]
    [InlineData(TriggerKind.Push, true, null, "Replayed as one push to 'main'.")]
    [InlineData(TriggerKind.PullRequest, false, "feat/a", "Replayed as pull requests from 'feat/a' to 'main', commit by commit.")]
    [InlineData(TriggerKind.PullRequest, true, null, "Replayed as one pull request to 'main'.")]
    public void TheFirstLineSaysWhatTheCommitsAreReplayedAs(TriggerKind kind, bool asOne, string? source, string expected)
    {
        _shop.CommitShop();

        TriggerHistoryWriter.DescribeReplay(_shop.Replay(new HistoryRequest { Range = "main..main", Kind = kind, AsOne = asOne, Source = source }))
            .ShouldBe(expected);
    }

    [Fact]
    public void OneStepOfManyCommitsSaysHowMany()
    {
        var first = _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");
        var last = _shop.Change("fix: 2", "a.txt");

        var lines = GetText(_shop.Replay(new HistoryRequest { Range = $"{first.Sha}..main", AsOne = true })).Split('\n');

        lines[1].ShouldBe($"Commits {Short(first)}..{Short(last)}: 1 step, 1 started something.");
        lines[3].ShouldBe($"{Short(last)}  2026-01-01 12:03  2 commits, the last one is: fix: 2");
        lines[4].ShouldBe("  2 commits, 2 changed files, 3 affected items: ., src/Shop/Core, src/Shop/Web");
    }

    [Theory]
    [InlineData(1, "1 commit cannot be planned, so nobody knows whether it fits.")]
    [InlineData(2, "2 commits cannot be planned, so nobody knows whether they fit.")]
    public void AFilterSaysHowManyCommitsNobodyKnows(int count, string expected)
    {
        _shop.CommitShop();

        for (var number = 0; number < count; number++)
        {
            _shop.Git.Commit("build: break it", ("mrepo.json", "{" + new string(' ', number)));
        }

        var history = _shop.Replay(new HistoryRequest { Range = $"main~{count}..main", Filter = new HistoryFilter { Item = "src/Shop" } });

        TriggerHistoryWriter.DescribeRange(history).ShouldEndWith(expected);
    }

    [Fact]
    public void ANoteOfAPlanIsWrittenOnce()
    {
        _shop.CommitShop();
        _shop.Git.Commit("fix: unreadable", ("src/Shop/Web/Web.csproj", "<Project"));
        var trailer = _shop.Git.Commit("ci: again\n\nMrepo-Trigger: deploy src/Shop/Api\n\nPlease.", ("a.txt", "1"));

        var text = GetText(_shop.Replay("main~2..main"));

        text.Split('\n').Count(line => line.StartsWith("  Note: src/Shop/Web/Web.csproj cannot be read")).ShouldBe(1);
        text.Split('\n').Count(line => line.StartsWith("  Note: ") && line.Contains("Mrepo-Trigger") && line.Contains(Short(trailer))).ShouldBe(1);
    }

    [Fact]
    public void NothingToReplayIsSaid()
    {
        var head = _shop.CommitShop();

        TriggerHistoryWriter.DescribeRange(_shop.Replay("main..main")).ShouldBe($"Commits {Short(head)}..{Short(head)}: no commit.");
    }

    [Fact]
    public void TheFirstCommitSaysWhyEverythingIsAffected()
    {
        _shop.CommitShop();

        GetText(_shop.Replay()).ShouldContain("  Every item counts as affected, because there is no commit before it.\n");
    }

    [Fact]
    public void ACommitCannotWriteCommandsIntoALog()
    {
        var first = _shop.CommitShop();

        // Windows has no such file, but git does. The list of the changed files begins a line with its name.
        var database = _shop.Git.Repository.ObjectDatabase;
        var tree = TreeDefinition.From(first).Add("::warning::a.txt", database.CreateBlob(new MemoryStream()), Mode.NonExecutableFile);
        var file = database.CreateCommit(first.Author, first.Author, "::error::x \u001b[31m \u202Ereversed", database.CreateTree(tree), [first], false);
        tree.Add("mrepo.json", database.CreateBlob(new MemoryStream("{"u8.ToArray())), Mode.NonExecutableFile);
        var broken = database.CreateCommit(first.Author, first.Author, "##[group]x", database.CreateTree(tree), [file], false);

        var lines = TriggerHistoryWriter.CreateText(_shop.Replay($"{first.Sha}..{broken.Sha}"), true).ToList();

        lines.ShouldContain("    : :warning::a.txt");

        foreach (var line in lines)
        {
            line.TrimStart().ShouldNotStartWith("::");
            line.ShouldNotContain("##[");
            line.ShouldNotContain('\u001b');
            line.ShouldNotContain('\u202E');
        }
    }

    private static string GetText(TriggerHistory history, bool withReasons = false)
    {
        return string.Join('\n', TriggerHistoryWriter.CreateText(history, withReasons));
    }

    private static string Short(Commit commit)
    {
        return commit.Sha[..7];
    }
}
