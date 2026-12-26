using Shouldly;
using Xunit;
using static _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>A sweep lists no more than the filters of its triggers need, each entity once.</summary>
public class SweepPrefixTests
{
    [Fact]
    public async Task Each_literal_beginning_is_listed_after_the_other()
    {
        var polling = await StartAsync(On("out/*.txt", "out"), On("in/2026/**/*.txt", "in"));
        polling.Volume.Put("a.txt", "in/2025/a.txt", "in/2026/a.txt", "in/2026/b.txt", "in/2026/c.txt", "in/2026/d/d.txt", "out/a.txt", "out/b.pdf");

        await polling.PassAndSweepAsync();

        polling.Volume.Pages.ShouldBe([("in/2026/", null), ("in/2026/", "in/2026/d/d.txt"), ("out/", null)]);
        polling.Started.ShouldBe(["in in/2026/a.txt", "in in/2026/b.txt", "in in/2026/c.txt", "in in/2026/d/d.txt", "out out/a.txt"]);
    }

    [Theory]
    [InlineData(new[] { "in/*.txt", "in/2026/*.txt", "in/2026/12/*" }, new[] { "in/" })]
    [InlineData(new[] { "in/*", "inbox/*", "in*" }, new[] { "in" })]
    [InlineData(new[] { "in/*", "inbox/*" }, new[] { "in/", "inbox/" })]
    [InlineData(new[] { "in/a.txt", "in/a.txt" }, new[] { "in/a.txt" })]
    [InlineData(new[] { "in/*", "**/*.txt" }, new[] { "" })]
    [InlineData(new[] { "in/*", null }, new[] { "" })]
    public void A_prefix_that_another_one_covers_is_left_out(string?[] filters, string[] expected)
    {
        var crumbs = filters.Select(static filter => new VolumeCrumb(On(filter), [new VolumeFilter(filter)]));

        crumbs.GetPrefixes().ShouldBe(expected);
    }

    [Fact]
    public async Task Overlapping_triggers_start_a_crumb_once()
    {
        var polling = await StartAsync(On("in/*"), On("in/*.txt"), On("**/*.txt"), On("in/*", "other"));
        polling.Volume.Put("in/a.txt");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/a.txt", "other in/a.txt"]);
    }

    /// <summary>The version of the next silo listens to more. What the sweep has not listed is found by the next one.</summary>
    [Fact]
    public async Task A_sweep_finishes_with_its_prefixes_when_an_update_makes_them_wider()
    {
        var polling = await StartAsync(On("in/*"));
        polling.Volume.Put("in/1", "in/2", "in/3", "in/4", "a");
        polling.Pass(TimeSpan.FromMinutes(10));
        await polling.TickAsync();
        await polling.TurnAsync();

        polling.Restart(On("in/*"), On("*", "wide"));
        await polling.SweepAsync();
        polling.Started.ShouldBe(["crumb in/1", "crumb in/2", "crumb in/3", "crumb in/4"]);
        polling.Volume.Put("b", "in/5");
        await polling.PassAndSweepAsync();

        polling.Started.Skip(4).ShouldBe(["wide b", "crumb in/5"]);
    }

    /// <summary>The token belongs to its prefix. With another one the listing would pass over what is before it.</summary>
    [Fact]
    public async Task A_sweep_finishes_with_its_prefixes_when_an_update_makes_them_narrower()
    {
        var polling = await StartAsync(On(null, "wide"), On("in/*"));
        polling.Volume.Put("a1", "a2", "a3", "a4", "in/1", "in/2", "in/3");
        polling.Pass(TimeSpan.FromMinutes(10));
        await polling.TickAsync();
        await polling.TurnAsync();

        polling.Restart(On("in/*"));
        await polling.SweepAsync();

        polling.Started.ShouldBe(["wide a1", "wide a2", "wide a3", "crumb in/1", "crumb in/2", "crumb in/3"]);
        polling.Stored.Sweep.ShouldBeNull();
    }

    private static async Task<TestPolling> StartAsync(params ActionModel<VolumeActionAttribute, string>[] triggers)
    {
        var polling = new TestPolling(triggers);
        await polling.StartAsync();
        return polling;
    }
}
