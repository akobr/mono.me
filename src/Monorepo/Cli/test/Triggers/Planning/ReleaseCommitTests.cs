using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Planning;

public class ReleaseCommitTests
{
    private static readonly MemorySnapshot Snapshot = new(
        "src/Area/version.json",
        "src/Area/App/App.csproj",
        "src/Area/Own/version.json",
        "src/Area/Own/Own.csproj",
        "src/Area/Own/Deep/Deep.csproj",
        "src/v.2/v.2.csproj");

    [Theory]
    [InlineData("release: release of Area/v.1.2.0", "src/Area")]
    [InlineData("release: release of Area/App/v.1.2.0-beta.1", "src/Area/App")]
    [InlineData("release(Area): release of Area/v.1.2.0 (#123)", "src/Area")]
    [InlineData("release: release of v.2/v.1.0.0", "src/v.2")]
    [InlineData("release: release of v.1.0.0", ".")]
    [InlineData("release: release of Unknown/v.1.0.0", null)]
    [InlineData("release: something", null)]
    [InlineData("release: release of Area/v.1.2.0 and more", null)]
    public void FindItem_ReadsTheSubject(string subject, string? expected)
    {
        var items = RepositoryItems.Create(Snapshot, TriggersConfigurationReader.Read("{}"));

        ReleaseCommit.FindItem(subject, items)?.Path.ShouldBe(expected);
        (ReleaseCommit.FindItem(subject, items) is null).ShouldBe(expected is null);
    }

    [Fact]
    public async Task FindItem_TakesNoLongerForACraftedSubject()
    {
        var items = RepositoryItems.Create(Snapshot, TriggersConfigurationReader.Read("{}"));
        var subject = $"release: {Repeat("release of a", 20_000)}{Repeat("/v.1", 20_000)} x";

        // On another thread, so that it fails instead of running for minutes.
        var item = await Task
            .Run(() => ReleaseCommit.FindItem(subject, items), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        item.ShouldBeNull();

        static string Repeat(string text, int count)
        {
            return string.Concat(Enumerable.Repeat(text, count));
        }
    }

    [Theory]
    [InlineData("release: release of v.1.0.0", "v.1.0.0")]
    [InlineData("release: release of Shop/v.1.1.0", "Shop/v.1.1.0")]
    [InlineData("release: release of Shop/Api/v.2.0.0-beta.1", "Shop/Api/v.2.0.0-beta.1")]
    [InlineData("release: release of Shop/v.1.1.0 (#12)", "Shop/v.1.1.0")]
    [InlineData("release: 2.0", null)]
    [InlineData("release:", null)]
    [InlineData("release: release of a new world", null)]
    [InlineData("release: release of Shop/v.next", null)]
    [InlineData("release: release of Shop/v.1.1.0 and more", null)]
    [InlineData("release: release of My Shop/v.1.1.0", null)]
    [InlineData("Revert \"release: release of Shop/v.1.1.0\"", null)]
    [InlineData("release(Shop): release of Shop/v.1.1.0", null)]
    [InlineData("fix: release of Shop/v.1.1.0", null)]
    public void FindTag_TakesOnlyTheExactMessage(string subject, string? expected)
    {
        ReleaseCommit.FindTag(subject).ShouldBe(expected);
    }

    [Theory]
    [InlineData("v.1.0.0")]
    [InlineData("Shop/Api/v.2.0.0-beta.1")]
    public void FindTag_ReadsWhatCreateMessageWrites(string tag)
    {
        ReleaseCommit.FindTag(ReleaseCommit.CreateMessage(tag)).ShouldBe(tag);
    }

    [Theory]
    [InlineData("src/Area", "src/Area", true)]
    [InlineData("src/Area/App", "src/Area", true)]
    [InlineData("src/Area/Own", "src/Area", false)]
    [InlineData("src/Area/Own/Deep", "src/Area", false)]
    [InlineData("src/Area/Own/Deep", "src/Area/Own", true)]
    [InlineData("src/v.2", "src/Area", false)]
    [InlineData("src/Area", ".", false)]
    [InlineData("src/v.2", ".", true)]
    public void IsReleasedWith_StopsAtAnotherVersion(string item, string released, bool expected)
    {
        ReleaseCommit.IsReleasedWith(item, released, Snapshot).ShouldBe(expected);
    }
}
