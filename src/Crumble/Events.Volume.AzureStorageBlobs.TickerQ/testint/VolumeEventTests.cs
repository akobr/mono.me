using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TickerQ.Utilities.Enums;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>
/// The volume event in applications of one process, whose blobs are in Azurite. Each test has a name of its own for its
/// application, which begins without a position then.
/// </summary>
public class VolumeEventTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private readonly VolumeLog _log = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private BlobContainerClient Files => azurite.Blobs.GetBlobContainerClient("files");

    [Fact]
    public async Task A_new_blob_starts_its_crumb_once_with_the_path_and_the_event()
    {
        var volume = azurite.Blobs.GetBlobContainerClient("scans");
        await UploadOldAsync(volume, "in/old.txt");
        await using var application = await Application.StartAsync(azurite.Blobs, _log);

        await UploadAsync(volume, "in/2027/a.txt", "in/a.pdf");
        await WaitForPathsAsync(1);
        await WaitForMoreSweepsAsync();

        var start = _log.Starts.ShouldHaveSingleItem();
        (start.Path, start.ContextKey, start.Content).ShouldBe(("in/2027/a.txt", "default", "content of in/2027/a.txt"));
        start.Properties.ShouldBe(
            new Dictionary<string, object>
            {
                [VolumeKeys.PropertyName] = "scans",
                [EventKeys.TypePropertyName] = "volume",
                [EventKeys.IdPropertyName] = "scans/in/2027/a.txt",
            },
            ignoreOrder: true);
    }

    [Fact]
    public async Task What_came_while_the_application_was_stopped_starts_after_the_next_start()
    {
        string[] paths = [.. Enumerable.Range(0, 25).Select(static index => $"between/{index:00}")];
        await UploadOldAsync(Files, "between/old");

        await using (await StartAsync("between"))
        {
            await UploadAsync(Files, "between/a");
            await WaitForPathsAsync(1);
        }

        // of more than two pages, so the position has a token of the storage too
        await UploadAsync(Files, paths);

        await using (await StartAsync("between"))
        {
            await WaitForPathsAsync(26);
            await WaitForMoreSweepsAsync();
        }

        _log.Paths.ShouldBe(["between/a", .. paths], ignoreOrder: true);
    }

    [Fact]
    public async Task An_application_with_another_name_has_a_position_of_its_own()
    {
        var otherLog = new VolumeLog();
        await using var application = await StartAsync("first");
        await UploadAsync(Files, "names/a");
        await WaitForPathsAsync(1);
        await UploadOldAsync(Files, "names/b");

        await using var other = await Application.StartAsync(azurite.Blobs, otherLog, "second");
        await UploadAsync(Files, "names/c");
        await WaitForAsync(() => otherLog.Paths.Any() && _log.Paths.Count() >= 3);
        await WaitForMoreSweepsAsync();

        _log.Paths.ShouldBe(["names/a", "names/b", "names/c"], ignoreOrder: true);
        otherLog.Paths.ShouldBe(["names/c"]);
        var positions = azurite.Blobs.GetBlobContainerClient("crumble-volume-events").GetBlobsAsync(cancellationToken: Cancellation);
        var names = await positions.Select(static blob => blob.Name).ToListAsync(Cancellation);
        names.ShouldContain("first/files.json");
        names.ShouldContain("second/files.json");
    }

    [Fact]
    public async Task Nothing_starts_while_TickerQ_is_stopped_and_nothing_is_lost()
    {
        await using var application = await StartAsync("stopped");
        await UploadAsync(Files, "stopped/a");
        await WaitForPathsAsync(1);

        await application.StopTickerQAsync();
        await UploadAsync(Files, "stopped/b");
        await WaitForMoreSweepsAsync();
        _log.Paths.ShouldBe(["stopped/a"]);

        await application.StartTickerQAsync();
        await WaitForPathsAsync(2);
        await WaitForMoreSweepsAsync();
        _log.Paths.ShouldBe(["stopped/a", "stopped/b"]);
    }

    [Fact]
    public async Task A_TickerQ_that_is_started_by_hand_starts_the_polling_with_it()
    {
        await using var application = await Application.StartAsync(azurite.Blobs, _log, "manual", TickerQStartMode.Manual);
        await UploadAsync(Files, "manual/a");
        await WaitForMoreSweepsAsync();
        _log.Paths.ShouldBeEmpty();

        await application.StartTickerQAsync();
        await WaitForPathsAsync(1);

        _log.Paths.ShouldBe(["manual/a"]);
    }

    /// <summary>The host stops what was registered last first, and the messages wait for their crumbs then.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_the_stop_waits_for_a_message_no_blob_starts_a_crumb_and_none_is_lost(bool messagesFirst)
    {
        var name = messagesFirst ? "held-first" : "held-last";
        await azurite.Queues.GetQueueClient("held").SendMessageAsync("text", Cancellation);
        await using var application = await Application.StartAsync(
            azurite.Blobs,
            _log,
            name,
            addBefore: messagesFirst ? AddMessages : null,
            addAfter: messagesFirst ? null : AddMessages);
        await _log.MessageArrived.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await UploadAsync(Files, $"{name}/a");
        await WaitForPathsAsync(1); // and so the volume has a position

        var stop = application.StopAsync();
        await UploadAsync(Files, $"{name}/b");
        await WaitForMoreSweepsAsync();
        _log.Paths.ShouldBe([$"{name}/a"]);
        stop.IsCompleted.ShouldBeFalse();
        _log.MessageEnd.SetResult();
        await stop.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        await using var next = await StartAsync(name);
        await WaitForPathsAsync(2);
        _log.Paths.ShouldBe([$"{name}/a", $"{name}/b"]);

        void AddMessages(IServiceCollection services) => services.AddSingleton(azurite.Queues).AddMessageEvents();
    }

    /// <summary>A computer that slept can be some seconds wrong. What is new is for the storage to say.</summary>
    [Fact]
    public async Task A_clock_that_is_ahead_of_the_storage_does_not_change_what_is_new()
    {
        await UploadOldAsync(Files, "ahead/old");
        await using var application = await Application.StartAsync(azurite.Blobs, _log, "ahead", clock: new ClockAhead());
        await UploadAsync(Files, "ahead/new");
        await WaitForPathsAsync(1);
        await WaitForMoreSweepsAsync();

        _log.Paths.ShouldBe(["ahead/new"]);
    }

    private static async Task UploadAsync(BlobContainerClient volume, params string[] paths)
    {
        foreach (var path in paths)
        {
            await volume.UploadBlobAsync(path, BinaryData.FromString($"content of {path}"), Cancellation);
        }
    }

    /// <summary>The storage has whole seconds, and a blob from the second of a first start is new. So the next start comes after it.</summary>
    private static async Task UploadOldAsync(BlobContainerClient volume, string path)
    {
        await UploadAsync(volume, path);
        var blob = volume.GetBlobClient(path);

        // by both clocks, because a start takes the earlier one
        await WaitForAsync(async () =>
        {
            var answer = await blob.GetPropertiesAsync(cancellationToken: Cancellation);
            var next = answer.Value.CreatedOn.AddSeconds(1);
            return answer.GetRawResponse().Headers.Date >= next && DateTimeOffset.UtcNow >= next;
        });
    }

    private static Task WaitForAsync(Func<bool> condition) => WaitForAsync(() => Task.FromResult(condition()));

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!await condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    /// <summary>A blob that would start its crumb again does it in this time.</summary>
    private static Task WaitForMoreSweepsAsync() => Task.Delay(Application.SettlingTime + (3 * Application.Interval), Cancellation);

    private Task<Application> StartAsync(string name) => Application.StartAsync(azurite.Blobs, _log, name);

    private Task WaitForPathsAsync(int count) => WaitForAsync(() => _log.Paths.Count() >= count);

    private sealed class ClockAhead : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow().AddSeconds(5);
    }
}
