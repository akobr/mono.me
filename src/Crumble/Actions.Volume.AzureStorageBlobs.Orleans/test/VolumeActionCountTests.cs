using _42.Crumble.Testing;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Orleans.Runtime;
using Orleans.Timers;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>Each run of a volume action is in the metric <c>crumble.actions</c> once.</summary>
public sealed class VolumeActionCountTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Actions);

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task Each_blob_that_is_handled_is_one_success()
    {
        await FindAsync(["in/a.txt", "in/b.txt", "in/c.json"], static () => Task.CompletedTask);

        _runs.Outcomes.ShouldBe(["success", "success"]);
    }

    [Fact]
    public async Task A_blob_whose_crumb_fails_is_one_failure()
    {
        await FindAsync(["in/a.txt"], static () => throw new InvalidOperationException("crumb"));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    /// <summary>
    /// One tick of the reminder of the grain, with an action for the text files in a folder. The grain does not wait
    /// for the crumb, but nothing here is really asynchronous, so the runs are over when the tick is.
    /// </summary>
    private static async Task FindAsync(string[] paths, Func<Task> crumb)
    {
        var action = new ActionModel<VolumeActionAttribute, string>
        {
            CrumbKey = "Tests.Crumb",
            Action = new VolumeActionAttribute { VolumeKey = "documents", PathFilter = "in/*.txt" },
            Executor = (_, _) => crumb(),
        };
        var blobs = AsyncPageable<BlobItem>.FromPages(
        [
            Page<BlobItem>.FromValues([.. paths.Select(static path => BlobsModelFactory.BlobItem(path))], null, Mock.Of<Response>()),
        ]);
        var volume = new Mock<BlobContainerClient>();
        volume
            .Setup(static mock => mock.GetBlobsAsync(It.IsAny<GetBlobsOptions>(), It.IsAny<CancellationToken>()))
            .Returns(blobs);
        var state = new Mock<IPersistentState<VolumeActionPoolingState>>();
        state.SetupProperty(static mock => mock.State, new VolumeActionPoolingState(null, null));

        var grain = new VolumeActionPoolingGrain(
            Mock.Of<IActionRegistry>(registry => registry.GetActions<VolumeActionAttribute, string>() == new[] { action }),
            Mock.Of<IReminderRegistry>(),
            Mock.Of<ITimerRegistry>(),
            Mock.Of<BlobServiceClient>(client => client.GetBlobContainerClient("documents") == volume.Object),
            state.Object,
            Mock.Of<IOptionsMonitor<VolumePoolingSettings>>(static options => options.CurrentValue == new VolumePoolingSettings()),
            Mock.Of<IGrainContext>(static context => context.GrainId == GrainId.Create("v", "VolumePooling:documents")),
            Mock.Of<IServiceProvider>(),
            NullLogger<VolumeActionPoolingGrain>.Instance);

        await grain.ReceiveReminder("VolumePooling", new TickStatus(DateTime.UtcNow, TimeSpan.FromMinutes(1), DateTime.UtcNow));
    }
}
