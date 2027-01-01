using System.IO.Abstractions;
using _42.Crumble.Runtime.Orleans.IntegrationTests;
using _42.Crumble.Volume.FileSystem.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>
/// A cluster that polls folders every second, set up as an application does it. Its folders, its reminders and the states
/// of its grains stay when it is started again. Each test has one of its own, and uses the volume of its crumbs.
/// </summary>
/// <param name="parent">Where its folders are, or <see langword="null"/> for the usual place.</param>
internal sealed class FileCluster(string? parent = null) : IAsyncDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan SettlingTime = TimeSpan.FromSeconds(2);

    private static readonly string[] Volumes = ["arrivals", "silos", "scans", "rights", "locks", "late", "times"];

    private readonly KeptReminders _reminders = new();
    private readonly KeptStates _states = new();
    private InProcessTestCluster? _cluster;

    public TemporaryFolder Temporary { get; } = new(parent);

    public IFileSystem FileSystem => Temporary.FileSystem;

    /// <summary>Gets or sets what the silos that start from now on have in addition.</summary>
    public Action<IServiceCollection> Configure { get; set; } = static _ => { };

    public InProcessTestCluster Silos => _cluster ?? throw new InvalidOperationException("The cluster is not started.");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Starts the silos, and waits until the first sweep of the volume is complete. Each file from then on is new.</summary>
    public async Task StartAsync(string volumeKey, short silos = 2)
    {
        foreach (var volume in Volumes.Where(static volume => volume != "late"))
        {
            FileSystem.Directory.CreateDirectory(GetPath(volume));
        }

        var builder = new InProcessTestClusterBuilder(silos);
        builder.Options.ConfigureFileLogging = false;
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddReminders();
            silo.Services
                .Configure<ReminderOptions>(static options => options.MinimumReminderPeriod = Interval)
                .AddSingleton<IReminderTable>(_reminders)
                .AddSingleton<IGrainStorage>(_states)
                .AddCrumble()
                .AddCrumbs()
                .AddFileVolumeEvents(static settings =>
                {
                    settings.PoolingInterval = Interval;
                    settings.SettlingTime = SettlingTime;
                    settings.PageSize = 10;
                });

            Array.ForEach(Volumes, volume => silo.Services.AddFileVolume(volume, GetPath(volume)));
            Configure(silo.Services);
        });

        _cluster = builder.Build();
        await _cluster.DeployAsync();

        if (volumeKey != "late")
        {
            await WaitForAsync(() => Find(volumeKey)?.Parts is { Length: > 0 });
        }
    }

    public async Task StopAsync()
    {
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync();
            await _cluster.DisposeAsync();
            _cluster = null;
        }
    }

    /// <summary>Gets the real files for the silos, but something happens before one of the folders is listed.</summary>
    public IFileSystem CreateFiles(string volumeKey, Action beforeListing)
    {
        var files = FileSystem;
        var folder = GetPath(volumeKey);
        var directory = new Mock<IDirectory>();
        directory.Setup(static it => it.EnumerateFileSystemEntries(It.IsAny<string>())).Returns((string path) => files.Directory.EnumerateFileSystemEntries(path));
        directory.Setup(static it => it.Exists(It.IsAny<string>())).Returns((string path) =>
        {
            // each listing of a volume begins with this question
            if (path.StartsWith(folder, StringComparison.Ordinal))
            {
                beforeListing();
            }

            return files.Directory.Exists(path);
        });

        return Mock.Of<IFileSystem>(it =>
            it.Path == files.Path && it.File == files.File && it.FileInfo == files.FileInfo && it.FileStream == files.FileStream && it.DirectoryInfo == files.DirectoryInfo && it.Directory == directory.Object);
    }

    /// <summary>Gets what the polling of a volume remembers.</summary>
    public FileVolumeEventPoolingState? Find(string volumeKey) => _states.Find<FileVolumeEventPoolingState>($"VolumePooling:{volumeKey}");

    /// <summary>Gets the full path of a volume, or of something in it.</summary>
    public string GetPath(string volumeKey, string path = "") => FileSystem.Path.Join(Temporary.Volume, volumeKey, path);

    public void Write(string volumeKey, string path, string content = "content")
    {
        FileSystem.Directory.CreateDirectory(FileSystem.Path.GetDirectoryName(GetPath(volumeKey, path))!);
        FileSystem.File.WriteAllText(GetPath(volumeKey, path), content);
    }

    public async Task WaitForAsync(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    /// <summary>Waits until so many crumbs have run, and then for the time in which one more would start.</summary>
    public async Task<IEnumerable<string>> WaitForRunsAsync(string crumb, int count)
    {
        await WaitForAsync(() => FileCrumbs.RunsOf(crumb).Count() >= count);
        await Task.Delay(SettlingTime + (3 * Interval), Cancellation);
        return FileCrumbs.RunsOf(crumb);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Temporary.Dispose();
    }
}
