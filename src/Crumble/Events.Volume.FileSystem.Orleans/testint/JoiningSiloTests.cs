using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>A silo that starts next to others, as in an update. What it asks the grains of the volumes goes through Orleans here.</summary>
public class JoiningSiloTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>A page can take longer than a call may, and then the silo would not start.</summary>
    [Fact]
    public async Task A_silo_joins_while_the_disk_does_not_answer()
    {
        using var disk = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var cluster = new FileCluster();
        cluster.Configure = services => services.AddSingleton(CreateSlowFiles(cluster.FileSystem, cluster.GetPath("silos"), () =>
        {
            asked.TrySetResult();
            disk.Wait(Patience * 2);
        }));

        try
        {
            await cluster.StartAsync("late", silos: 1);
            await asked.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

            await Should.NotThrowAsync(cluster.Silos.StartAdditionalSiloAsync().WaitAsync(Patience, TestContext.Current.CancellationToken));
        }
        finally
        {
            disk.Set();
        }
    }

    /// <summary>The other silo does not have the volume yet. There the first sweep could not begin, and files that come before it would be old.</summary>
    [Fact]
    public async Task The_grain_of_a_new_volume_begins_on_the_silo_that_has_it()
    {
        string[] volumes = [.. Enumerable.Range(0, 8).Select(static number => $"new-{number}")];
        await using var cluster = new FileCluster();
        await cluster.StartAsync("late", silos: 1);
        cluster.Configure = services =>
        {
            foreach (var volume in volumes)
            {
                cluster.FileSystem.Directory.CreateDirectory(cluster.GetPath(volume));
                services.AddFileVolume(volume, cluster.GetPath(volume)).Configure<EventRegistryOptions>(registry => registry.RegisterEvent(CreateEvent(volume)));
            }
        };

        var silo = await cluster.Silos.StartAdditionalSiloAsync();

        var grains = await cluster.Silos.Client.GetGrain<IManagementGrain>(0).GetDetailedGrainStatistics();
        var places = grains.Where(static grain => grain.GrainId.Key.ToString()!.StartsWith("VolumePooling:new-", StringComparison.Ordinal)).ToArray();
        places.Length.ShouldBe(volumes.Length);
        places.ShouldAllBe(place => place.SiloAddress.Equals(silo.SiloAddress));
    }

    private static EventModel<VolumeEventAttribute, string> CreateEvent(string volume) => new()
    {
        CrumbKey = "Tests.New",
        Event = new VolumeEventAttribute { VolumeKey = volume },
        Executor = static (_, _) => Task.CompletedTask,
    };

    /// <summary>The real files, but something happens before one of the folders is listed.</summary>
    private static IFileSystem CreateSlowFiles(IFileSystem files, string folder, Action beforeListing)
    {
        var folders = new Mock<IDirectoryInfoFactory>();
        folders.Setup(static it => it.New(It.IsAny<string>())).Returns((string path) =>
        {
            if (path.StartsWith(folder, StringComparison.Ordinal))
            {
                beforeListing();
            }

            return files.DirectoryInfo.New(path);
        });

        return Mock.Of<IFileSystem>(it =>
            it.Path == files.Path && it.File == files.File && it.FileInfo == files.FileInfo && it.FileStream == files.FileStream && it.Directory == files.Directory && it.DirectoryInfo == folders.Object);
    }
}
