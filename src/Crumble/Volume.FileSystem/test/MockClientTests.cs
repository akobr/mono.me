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
        var files = new DeadMountFileSystem(Folder, "dead");
        files.AddFile(files.Path.Join(Folder, "in", "a.txt"), new MockFileData("a"));
        files.AddFile(files.Path.Join(Folder, "b.txt"), new MockFileData("b"));
        files.AddDirectory(files.Path.Join(Folder, "dead"));
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IFileSystem>(files).AddCrumble().AddFileVolume("default", Folder).BuildServiceProvider();
        var client = services.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext());
        var cancellation = TestContext.Current.CancellationToken;

        (await client.GetItems("in/", cancellation).ToArrayAsync(cancellation)).ShouldBe(["in/a.txt"]);
        (await client.GetItems("b", cancellation).ToArrayAsync(cancellation)).ShouldBe(["b.txt"]);
        (await Should.ThrowAsync<IOException>(async () => await client.GetItems(string.Empty, cancellation).ToArrayAsync(cancellation)))
            .Message.ShouldBe("The folder 'dead/' of the volume cannot be read: Transport endpoint is not connected");
    }

    private sealed class DeadMountFileSystem : MockFileSystem
    {
        public DeadMountFileSystem(string root, string name)
        {
            var dead = new Mock<IDirectoryInfo>();
            dead.Setup(static it => it.Name).Returns(name);
            dead.Setup(static it => it.Attributes).Throws(static () => new IOException("Transport endpoint is not connected"));
            dead.Setup(static it => it.EnumerateFileSystemInfos()).Throws(static () => new IOException("Transport endpoint is not connected"));
            var volume = new Mock<IDirectoryInfo>();
            volume.Setup(static it => it.EnumerateFileSystemInfos())
                .Returns(() => base.DirectoryInfo.New(root).EnumerateFileSystemInfos().Select(entry => entry.Name == name ? dead.Object : entry));
            var folders = new Mock<IDirectoryInfoFactory>();
            folders.Setup(static it => it.New(It.IsAny<string>())).Returns((string path) => base.DirectoryInfo.New(path));
            folders.Setup(it => it.New(Path.Join(root, name + Path.DirectorySeparatorChar))).Returns(dead.Object);
            folders.Setup(it => it.New(Path.Join(root, string.Empty))).Returns(volume.Object);
            DirectoryInfo = folders.Object;
        }

        public override IDirectoryInfoFactory DirectoryInfo { get; }
    }
}
