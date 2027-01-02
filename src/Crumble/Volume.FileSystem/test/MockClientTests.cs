using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.FileSystem.UnitTests;

public class MockClientTests : FileClientTests
{
    private readonly MockFileSystem _files = new();

    public MockClientTests()
    {
        Folder = _files.Path.GetFullPath("/data/scans");
        _files.AddDirectory(Folder);
    }

    protected override string Folder { get; }

    protected override IFileSystem FileSystem => _files;

    /// <summary>The place of a mount whose server or program is gone. Other folders have nothing to do with it.</summary>
    [Fact]
    public async Task A_folder_that_does_not_answer_is_an_exception_only_for_a_listing_that_needs_it()
    {
        var files = new ListedFileSystem(Folder, "dead", static () => throw new IOException("Transport endpoint is not connected"));
        files.AddFile(files.Path.Join(Folder, "in", "a.txt"), new MockFileData("a"));
        files.AddFile(files.Path.Join(Folder, "b.txt"), new MockFileData("b"));
        await using var services = CreateServices(files);
        var client = CreateClient(services);

        (await client.GetItems("in/", Cancellation).ToArrayAsync(Cancellation)).ShouldBe(["in/a.txt"]);
        (await client.GetItems("b", Cancellation).ToArrayAsync(Cancellation)).ShouldBe(["b.txt"]);
        (await Should.ThrowAsync<IOException>(async () => await client.GetItems(string.Empty, Cancellation).ToArrayAsync(Cancellation)))
            .Message.ShouldBe("The folder 'dead/' of the volume cannot be read: Transport endpoint is not connected");
    }

    /// <summary>.NET opens a folder before anybody asks for its entries. A disk with an open folder cannot be unmounted.</summary>
    [Fact]
    public async Task The_folders_are_not_opened_when_the_files_cannot_be_read()
    {
        IFileInfo[] files = [Mock.Of<IFileInfo>()];
        var broken = files.Select(static IFileInfo (_) => throw new IOException("Input/output error"));
        var folder = Mock.Of<IDirectoryInfo>(it => it.EnumerateFileSystemInfos() == broken && it.EnumerateFiles() == broken);
        var folders = Mock.Of<IDirectoryInfoFactory>(it => it.New(It.IsAny<string>()) == folder);
        var names = new Mock<IDirectory>();
        names.Setup(static it => it.Exists(It.IsAny<string>())).Returns(true);
        await using var services = CreateServices(Mock.Of<IFileSystem>(it =>
            it.Path == _files.Path && it.FileInfo == _files.FileInfo && it.Directory == names.Object && it.DirectoryInfo == folders));

        await Should.ThrowAsync<IOException>(async () => await CreateClient(services).GetItems(string.Empty, Cancellation).ToArrayAsync(Cancellation));

        names.Verify(static it => it.EnumerateDirectories(It.IsAny<string>()), Times.Never);
    }

    /// <summary>An account of Windows may not create a link to a file, so the tests on real files cannot have one everywhere.</summary>
    [Fact]
    public async Task A_link_is_refused_and_not_listed()
    {
        var outside = _files.Path.GetFullPath("/data/outside");
        _files.AddFile(_files.Path.Join(outside, "secret.txt"), new MockFileData("secret"));
        _files.File.CreateSymbolicLink(PathOf("link.txt"), _files.Path.Join(outside, "secret.txt"));
        _files.Directory.CreateSymbolicLink(PathOf("link"), outside);
        await WriteAsync("a.txt", "a");

        foreach (var path in new[] { "link.txt", "link/secret.txt", "link/new.txt" })
        {
            await Should.ThrowAsync<ArgumentException>(() => Client.GetContent(path, Cancellation));
            await Should.ThrowAsync<ArgumentException>(() => WriteAsync(path, "text"));
        }

        (await ListAsync(string.Empty)).ShouldBe(["a.txt"]);
        _files.File.ReadAllText(_files.Path.Join(outside, "secret.txt")).ShouldBe("secret");
    }

    /// <summary>A file in a cloud folder or on a volume with deduplication has the attribute of a link on Windows, and is none.</summary>
    [Fact]
    public async Task A_listing_has_a_file_that_only_looks_like_a_link_and_not_one_that_is_deleted_meanwhile()
    {
        var files = new ListedFileSystem(Folder, string.Empty, static () =>
        [
            Mock.Of<IFileInfo>(static file => file.Name == "cloud.txt" && file.Attributes == FileAttributes.ReparsePoint && file.Length == 1),
            CreateDeleted("deleted.txt"),
            Mock.Of<IFileInfo>(static file => file.Name == "last.txt" && file.Length == 1),
        ]);
        files.AddFile(files.Path.Join(Folder, "cloud.txt"), new MockFileData("a"));
        await using var services = CreateServices(files);

        (await CreateClient(services).GetItems(string.Empty, Cancellation).ToArrayAsync(Cancellation)).ShouldBe(["cloud.txt", "last.txt"]);

        static IFileInfo CreateDeleted(string name)
        {
            var file = new Mock<IFileInfo>();
            file.Setup(static it => it.Name).Returns(name);
            file.Setup(static it => it.Length).Throws(static () => new FileNotFoundException());
            return file.Object;
        }
    }

    /// <summary>
    /// The constructor of a crumb can hold the turn of its grain while it waits. A client that needs this turn would never
    /// finish, and one that uses files in it would hold the grain as long as the disk takes.
    /// </summary>
    [Fact]
    public async Task No_call_needs_or_holds_the_turn_of_a_grain()
    {
        var grain = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        var files = new WatchedFileSystem(grain);
        files.AddFile(files.Path.Join(Folder, "a.json"), new MockFileData("1"));
        await using var services = CreateServices(files);
        var client = CreateClient(services);
        using var content = new MemoryStream([1]);
        (string Name, Func<Task> Start)[] calls =
        [
            ("GetContent", () => client.GetContent("a.json", Cancellation)),
            ("GetModel", () => client.GetModel<int>("a.json", Cancellation)),
            ("WriteContent", () => client.WriteContent("b", content, Cancellation)),
            ("WriteModel", () => client.WriteModel("c", 1, Cancellation)),
            ("GetItems", () => ListAsync(client.GetItems(string.Empty, Cancellation))),
        ];

        foreach (var (name, start) in calls)
        {
            (await Task.Factory.StartNew(() => start().Wait(TimeSpan.FromSeconds(10)), Cancellation, TaskCreationOptions.None, grain)).ShouldBeTrue(name);

            // the file of a model can be open before anybody waits for it, and then it is closed in the turn, as by a caller of GetContent()
            (files.IsUsedInTurn && name != "GetModel").ShouldBeFalse(name);
            files.IsUsedInTurn = false;
        }

        // not with ToArrayAsync(), which needs the turn itself
        static async Task ListAsync(IAsyncEnumerable<string> items)
        {
            await foreach (var _ in items.ConfigureAwait(false))
            {
            }
        }
    }

    /// <summary>
    /// Otherwise a computer that loses its power can have the new name on its disk and not the content: an empty or half a
    /// file, where the old one was.
    /// </summary>
    [Fact]
    public async Task Content_is_on_the_disk_before_it_replaces_the_file()
    {
        var files = new FlushedFileSystem();
        var path = files.Path.Join(Folder, "a.txt");
        files.AddFile(path, new MockFileData("old"));
        files.OnFlush = () => files.File.ReadAllText(path).ShouldBe("old");
        await using var services = CreateServices(files);
        using var content = new MemoryStream(new byte[10_000]);

        await CreateClient(services).WriteContent("a.txt", content, Cancellation);

        files.Flushed.ShouldBe([10_000]);
        files.File.ReadAllBytes(path).Length.ShouldBe(10_000);
    }

    private static ServiceProvider CreateServices(IFileSystem files, string folder)
    {
        return new ServiceCollection().AddLogging().AddSingleton(files).AddCrumble().AddFileVolume("default", folder).BuildServiceProvider();
    }

    private static IVolumeClient CreateClient(IServiceProvider services)
    {
        return services.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext());
    }

    private ServiceProvider CreateServices(IFileSystem files) => CreateServices(files, Folder);

    /// <summary>One of the folders has what the test says.</summary>
    private sealed class ListedFileSystem : MockFileSystem
    {
        public ListedFileSystem(string root, string name, Func<IEnumerable<IFileSystemInfo>> list)
        {
            AddDirectory(Path.Join(root, name));
            var folder = new Mock<IDirectoryInfo>();
            folder.Setup(static it => it.EnumerateFileSystemInfos()).Returns(list);
            folder.Setup(static it => it.EnumerateFiles()).Returns(() => list().OfType<IFileInfo>());
            var folders = new Mock<IDirectoryInfoFactory>();
            folders.Setup(static it => it.New(It.IsAny<string>())).Returns((string path) =>
                path.TrimEnd(Path.DirectorySeparatorChar) == Path.Join(root, name).TrimEnd(Path.DirectorySeparatorChar) ? folder.Object : base.DirectoryInfo.New(path));
            DirectoryInfo = folders.Object;
        }

        public override IDirectoryInfoFactory DirectoryInfo { get; }
    }

    /// <summary>Knows how much of each new file was written when it went to the disk.</summary>
    private sealed class FlushedFileSystem : MockFileSystem
    {
        public FlushedFileSystem()
        {
            var streams = new Mock<IFileStreamFactory>();
            streams
                .Setup(static it => it.New(It.IsAny<string>(), FileMode.CreateNew, It.IsAny<FileAccess>(), It.IsAny<FileShare>(), It.IsAny<int>(), It.IsAny<bool>()))
                .Returns((string path, FileMode mode, FileAccess access, FileShare _, int _, bool _) => new FlushedStream(this, path, mode, access));
            FileStream = streams.Object;
        }

        public override IFileStreamFactory FileStream { get; }

        public List<long> Flushed { get; } = [];

        public Action OnFlush { get; set; } = static () => { };

        private sealed class FlushedStream(FlushedFileSystem files, string path, FileMode mode, FileAccess access) : MockFileStream(files, path, mode, access)
        {
            public override void Flush(bool flushToDisk)
            {
                base.Flush(flushToDisk);

                if (flushToDisk)
                {
                    files.OnFlush();
                    files.Flushed.Add(Length);
                }
            }
        }
    }

    /// <summary>Knows whether somebody has used it in the turn of a grain.</summary>
    private sealed class WatchedFileSystem(TaskScheduler grain) : MockFileSystem
    {
        public bool IsUsedInTurn { get; set; }

        public override IFile File => Watch(base.File);

        public override IFileInfoFactory FileInfo => Watch(base.FileInfo);

        public override IFileStreamFactory FileStream => Watch(base.FileStream);

        public override IDirectory Directory => Watch(base.Directory);

        public override IDirectoryInfoFactory DirectoryInfo => Watch(base.DirectoryInfo);

        private T Watch<T>(T part)
        {
            IsUsedInTurn |= TaskScheduler.Current == grain;
            return part;
        }
    }
}
