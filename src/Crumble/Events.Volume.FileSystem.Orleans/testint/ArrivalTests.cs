using System.IO.Compression;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>Each way in which a file can come into a folder, on the file system of this machine.</summary>
public class ArrivalTests
{
    private static readonly DateTime Older = new(2020, 2, 29, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Each_file_that_comes_into_the_folder_starts_its_crumbs_once()
    {
        await using var cluster = new FileCluster();
        var files = cluster.FileSystem;
        cluster.Write("arrivals", "old.txt");
        cluster.Write("arrivals", "replaced.txt");
        cluster.Write("arrivals", "untouched/old.txt");
        await cluster.StartAsync("arrivals");

        // created in the folder
        cluster.Write("arrivals", "created.txt");

        // written under another name, and then renamed
        cluster.Write("arrivals", "renamed.tmp");
        files.File.Move(cluster.GetPath("arrivals", "renamed.tmp"), cluster.GetPath("arrivals", "renamed.txt"));

        // finished earlier, and moved into the folder
        files.File.Move(WriteOutside("moved.txt"), cluster.GetPath("arrivals", "moved.txt"));

        // in a folder that is moved into the volume
        WriteOutside("folder/below/moved.txt");
        files.Directory.Move(files.Path.Join(cluster.Temporary.Outside, "folder"), cluster.GetPath("arrivals", "folder"));

        // a copy that keeps the time
        files.File.Copy(WriteOutside("copied.txt"), cluster.GetPath("arrivals", "copied.txt"));
        files.File.SetLastWriteTimeUtc(cluster.GetPath("arrivals", "copied.txt"), Older);

        // unpacked from an archive, by something that does not know IFileSystem, as each program that brings files
        WriteOutside("packed/unpacked.txt");
        ZipFile.CreateFromDirectory(files.Path.Join(cluster.Temporary.Outside, "packed"), files.Path.Join(cluster.Temporary.Outside, "packed.zip"));
        ZipFile.ExtractToDirectory(files.Path.Join(cluster.Temporary.Outside, "packed.zip"), cluster.GetPath("arrivals", "archive"));

        // already there, and changed: in its place, or by an older file that is renamed over it
        cluster.Write("arrivals", "old.txt", "changed");
        files.File.Move(WriteOutside("replaced.txt"), cluster.GetPath("arrivals", "replaced.txt"), overwrite: true);

        string[] arrived = ["created.txt", "renamed.txt", "moved.txt", "folder/below/moved.txt", "copied.txt", "archive/unpacked.txt"];
        string[] arrivedOrChanged = [.. arrived, "old.txt", "replaced.txt"];
        await cluster.WaitForAsync(() => FileCrumbs.RunsOf(nameof(FileCrumbs.NewOrChanged)).Count() >= arrivedOrChanged.Length);
        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.New), arrived.Length)).ShouldBe(arrived, ignoreOrder: true);
        FileCrumbs.RunsOf(nameof(FileCrumbs.NewOrChanged)).ShouldBe(arrivedOrChanged, ignoreOrder: true);

        string WriteOutside(string path)
        {
            var file = files.Path.Join(cluster.Temporary.Outside, path);
            files.Directory.CreateDirectory(files.Path.GetDirectoryName(file)!);
            files.File.WriteAllText(file, "older content");
            files.File.SetLastWriteTimeUtc(file, Older);
            return file;
        }
    }
}
