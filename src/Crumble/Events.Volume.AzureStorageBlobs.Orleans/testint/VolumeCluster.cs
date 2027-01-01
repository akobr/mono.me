using _42.Crumble.Runtime.Orleans.IntegrationTests;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>
/// A cluster that polls the volumes every second, set up as an application does it. Its reminders and the states of its
/// grains stay when it is started again.
/// </summary>
internal sealed class VolumeCluster : IAsyncDisposable
{
    /// <summary>How many blobs are in a page.</summary>
    public const int PageSize = 10;

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan SettlingTime = TimeSpan.FromSeconds(2);

    private readonly KeptReminders _reminders = new();
    private readonly KeptStates _states = new();
    private InProcessTestCluster? _cluster;

    public async Task StartAsync(BlobServiceClient blobs, short silos = 2)
    {
        var builder = new InProcessTestClusterBuilder(silos);
        builder.Options.ConfigureFileLogging = false;
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddReminders();
            silo.Services
                .Configure<ReminderOptions>(static options => options.MinimumReminderPeriod = Interval)
                .AddSingleton<IReminderTable>(_reminders)
                .AddSingleton<IGrainStorage>(_states)
                .AddSingleton(blobs)
                .AddCrumble()
                .AddCrumbs()
                .AddBlobVolumes()
                .AddBlobVolumeEvents(static settings =>
                {
                    settings.PoolingInterval = Interval;
                    settings.SettlingTime = SettlingTime;
                    settings.PageSize = PageSize;
                });
        });

        _cluster = builder.Build();
        await _cluster.DeployAsync();
    }

    /// <returns>Whether the storage of the grains has a position that is behind all blobs of the volume from this time.</returns>
    public bool IsSwept(string volumeKey, DateTimeOffset time) =>
        _states.Find<VolumeEventPoolingState>($"VolumePooling:{volumeKey}")?.SweptUntil > time;

    public async Task StopAsync()
    {
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync();
            await _cluster.DisposeAsync();
            _cluster = null;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
