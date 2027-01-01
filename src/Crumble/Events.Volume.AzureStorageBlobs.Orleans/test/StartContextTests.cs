using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

public class StartContextTests
{
    /// <summary>
    /// A path alone does not say where the entity is, and a crumb that is called later knows of the event only by these
    /// properties. They must not stay in the calls that the grain makes for itself.
    /// </summary>
    [Fact]
    public async Task A_crumb_starts_with_the_volume_of_its_path_and_the_event()
    {
        var volumes = new List<string>();
        var events = new List<string>();
        var left = new List<ICrumbExecutionContext?>();
        var polling = new TestPolling(On(null));
        polling.OnStart = () =>
        {
            var context = RunningCrumbContext.Current.ShouldNotBeNull();
            volumes.Add(context.GetVolumeKey());
            events.Add($"{context.Properties[EventKeys.TypePropertyName]} {context.Properties[EventKeys.IdPropertyName]}");
            return Task.CompletedTask;
        };
        polling.OnWrite = () =>
        {
            left.Add(RunningCrumbContext.Current);
            return Task.CompletedTask;
        };
        await polling.StartAsync();
        polling.Volume.Put("a", "b");

        await polling.PassAndSweepAsync();

        volumes.ShouldBe(["documents", "documents"]);
        events.ShouldBe(["volume documents/a", "volume documents/b"]);
        left.ShouldBe([null, null]);
    }
}
