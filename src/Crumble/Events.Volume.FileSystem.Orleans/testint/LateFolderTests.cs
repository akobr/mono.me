using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>A folder that is not there when the silos start.</summary>
public class LateFolderTests
{
    /// <summary>It can be a disk that is mounted late. What is on it was there before.</summary>
    [Fact]
    public async Task The_folder_can_come_after_the_silos()
    {
        var listings = 0;
        await using var cluster = new FileCluster();
        cluster.Configure = services => services.AddSingleton(cluster.CreateFiles("late", () => Interlocked.Increment(ref listings)));
        await cluster.StartAsync("late");

        // the second one begins after the first one has not found the folder
        await cluster.WaitForAsync(() => Volatile.Read(ref listings) >= 2);
        cluster.FileSystem.Directory.CreateDirectory(cluster.FileSystem.Path.Join(cluster.Temporary.Outside, "disk"));
        cluster.FileSystem.File.WriteAllText(cluster.FileSystem.Path.Join(cluster.Temporary.Outside, "disk", "old"), "content");
        cluster.FileSystem.Directory.Move(cluster.FileSystem.Path.Join(cluster.Temporary.Outside, "disk"), cluster.GetPath("late"));
        await cluster.WaitForAsync(() => cluster.Find("late")?.Parts is { Length: > 0 });

        cluster.Write("late", "new");

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.Late), 1)).ShouldBe(["new"]);
    }
}
