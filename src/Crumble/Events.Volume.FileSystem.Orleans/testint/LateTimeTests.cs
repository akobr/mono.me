using _42.Crumble.Volume.FileSystem.IntegrationTests;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>A file with a time after the year 9999.</summary>
public class LateTimeTests
{
    /// <summary>Without care for it no sweep gets past the file, and nothing in the volume starts a crumb any more.</summary>
    [Fact]
    public async Task A_time_that_is_too_late_for_DotNet_stops_nothing()
    {
        await using var cluster = new FileCluster { Temporary = new TemporaryFolder(LateTimes.Root) };
        await cluster.StartAsync("times");
        cluster.Write("times", "late");
        cluster.FileSystem.SetLateTime(cluster.GetPath("times", "late"));
        cluster.Write("times", "in/new");

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithTimes), 2)).ShouldBe(["late", "in/new"], ignoreOrder: true);
    }
}
