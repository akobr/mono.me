using System.Collections.Concurrent;
using _42.Crumble.Testing;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Storage;
using Orleans.TestingHost;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// The grain that polls a volume when silos join, stop, or do not have the volume events. Each test has a cluster of its
/// own and sends the ticks, and the blobs match no crumb.
/// </summary>
public sealed class VolumePollingTests : IAsyncDisposable
{
    private readonly KeptReminders _reminders = new();
    private readonly KeptStates _states = new();
    private readonly TestVolume _volume = new("invoices", "receipts");
    private InProcessTestCluster? _cluster;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// A silo that joins asks the grain whether the volume is polled. If the grain does not answer during a page, the call
    /// fails after 30 seconds, which is longer than this test waits.
    /// </summary>
    [Fact]
    public async Task A_silo_joins_while_the_storage_does_not_answer()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _volume.OnList = cancellation =>
        {
            asked.TrySetResult();
            return Task.Delay(Timeout.Infinite, cancellation);
        };
        var cluster = await StartAsync(silos: 1);
        await TickAsync(cluster.Client);
        await asked.Task.WaitAsync(Rendezvous.Timeout, Cancellation);

        await Should.NotThrowAsync(cluster.StartAdditionalSiloAsync().WaitAsync(Rendezvous.Timeout, Cancellation));
    }

    /// <summary>The grain can be on a silo that only references the package of the volume events. It has to activate there without a client.</summary>
    [Fact]
    public async Task A_silo_without_volume_events_takes_a_tick_and_does_nothing()
    {
        var cluster = await StartAsync(silos: 1, hasVolumeEvents: false);

        await Should.NotThrowAsync(TickAsync(cluster.Client));

        _reminders.Rows.ShouldBeEmpty();
    }

    /// <summary>
    /// Orleans migrates a grain with a waiting call when its silo stops, and its state comes along from memory. The next
    /// silo must not go on from a position that the storage does not have, and the call must not get lost.
    /// </summary>
    [Fact]
    public async Task A_position_that_was_not_stored_holds_the_sweep_also_on_the_next_silo()
    {
        var cluster = await StartAsync(silos: 2);
        _volume.Put("in/1", "in/2", "in/3", "in/4", "in/5");
        _volume.Clock.Advance(TimeSpan.FromMinutes(10));
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new TaskCompletionSource();
        var pagesBeforeWrites = new ConcurrentQueue<string?>();
        _states.OnWrite = () =>
        {
            pagesBeforeWrites.Enqueue(_volume.Pages.Last().Token);
            _ = firstWrite.TrySetResult() || secondWrite.TrySetResult();
            return storage.Task;
        };

        await TickAsync(cluster.Client);
        await firstWrite.Task.WaitAsync(Rendezvous.Timeout, Cancellation);
        cluster.TryGetGrainContext(GetPolling(cluster.Client).GetGrainId(), out var context).ShouldBeTrue();
        var stopped = cluster.GetSiloForAddress(context.Address.SiloAddress!).ShouldNotBeNull();
        var other = cluster.GetActiveSilos().Single(silo => silo != stopped).ServiceProvider.GetRequiredService<IGrainFactory>();
        var waiting = TickAsync(other);
        await GetPolling(other).IsPooling();

        var stopping = cluster.StopSiloAsync(stopped);
        var question = await AskUntilNoAnswerAsync(GetPolling(other));
        storage.SetException(new InvalidOperationException("storage"));
        await stopping.WaitAsync(Rendezvous.Timeout, Cancellation);
        await Should.NotThrowAsync(Task.WhenAll(waiting, question).WaitAsync(Rendezvous.Timeout, Cancellation));
        await secondWrite.Task.WaitAsync(Rendezvous.Timeout, Cancellation);
        pagesBeforeWrites.ShouldAllBe(static token => token == null);

        _states.OnWrite = static () => Task.CompletedTask;
        await TickAsync(other);
        await WaitForAsync(() => _volume.Pages.Any(static page => page.Token == "in/5"));
        _volume.Pages.Select(static page => page.Token).Distinct().ShouldBe([null, "in/3", "in/5"]);
    }

    public async ValueTask DisposeAsync()
    {
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync();
            await _cluster.DisposeAsync();
        }
    }

    private static IVolumeEventPoolingGrain GetPolling(IGrainFactory grains) => grains.GetGrain<IVolumeEventPoolingGrain>("VolumePooling:invoices");

    private static Task TickAsync(IGrainFactory grains)
    {
        return GetPolling(grains).AsReference<IRemindable>().ReceiveReminder("VolumePooling", new TickStatus(default, TimeSpan.FromMinutes(10), default));
    }

    /// <summary>The grain answers during a page, until its silo wants to deactivate it and waits for the end of the page.</summary>
    /// <returns>The question that waits, as the one of a silo that starts now does.</returns>
    private static async Task<Task> AskUntilNoAnswerAsync(IVolumeEventPoolingGrain polling)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(Rendezvous.Timeout);
        Task question;

        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), patience.Token);
            question = polling.IsPooling();
        }
        while (await Task.WhenAny(question, Task.Delay(TimeSpan.FromMilliseconds(500), patience.Token)) == question);

        patience.Token.ThrowIfCancellationRequested();
        return question;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(Rendezvous.Timeout);

        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), patience.Token);
        }
    }

    private async Task<InProcessTestCluster> StartAsync(short silos, bool hasVolumeEvents = true)
    {
        _volume.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        var builder = new InProcessTestClusterBuilder(silos);
        builder.Options.ConfigureFileLogging = false;
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddReminders();
            silo.Services
                .AddSingleton<IReminderTable>(_reminders)
                .AddSingleton<IGrainStorage>(_states)
                .AddCrumble()
                .AddCrumbs();

            if (hasVolumeEvents)
            {
                silo.Services
                    .AddSingleton(_volume.Client)
                    .AddBlobVolumes()
                    .AddBlobVolumeEvents(static settings => settings.PageSize = 2);
            }
        });

        _cluster = builder.Build();
        await _cluster.DeployAsync();
        return _cluster;
    }
}
