using Shouldly;
using Xunit;
using static _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

public class StartContextTests
{
    /// <summary>A path alone does not say where the entity is. The volume must not stay in the calls that the grain makes for itself.</summary>
    [Fact]
    public async Task A_crumb_starts_with_the_volume_of_its_path()
    {
        var volumes = new List<string>();
        var left = new List<int>();
        var polling = new TestPolling(On(null));
        polling.OnStart = () =>
        {
            volumes.Add(GetContext().GetVolumeKey());
            return Task.CompletedTask;
        };
        polling.OnWrite = () =>
        {
            left.Add(GetContext().Properties.Count);
            return Task.CompletedTask;
        };
        await polling.StartAsync();
        polling.Volume.Put("a", "b");

        await polling.PassAndSweepAsync();

        volumes.ShouldBe(["documents", "documents"]);
        left.ShouldBe([0, 0]);

        static ICrumbExecutionContext GetContext() => OrleansCrumbExecutionContext.FromRequestContext();
    }
}
