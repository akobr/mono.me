using System.IO.Abstractions.TestingHelpers;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Storage;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Storage;

public sealed class FolderRecordingStoreTests
{
    private const string Timeline = "SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.timeline.json";

    private static readonly string Root = MockUnixSupport.Path(@"C:\suite\bin\recordings");

    private readonly MockFileSystem files = new();

    [Fact]
    public async Task PutListAndOpen_KeepTheFilesUnderTheFolder()
    {
        var store = new FolderRecordingStore(Root, files);

        await store.PutAsync(Timeline, Content("{}"), "application/json", TestContext.Current.CancellationToken);
        await store.PutAsync("SCH-TYP-07/case-SCH-TYP-07-20261219-3a6b6db.webm", Content("video"), "video/webm", TestContext.Current.CancellationToken);

        files.File.ReadAllText(files.Path.Combine(Root, "SCH-TYP-06", "case-SCH-TYP-06-20261219-3a6b6db.timeline.json")).ShouldBe("{}");
        store.Kind.ShouldBe("Folder");
        (await store.ListAsync(string.Empty, TestContext.Current.CancellationToken)).Select(file => file.Path)
            .ShouldBe([Timeline, "SCH-TYP-07/case-SCH-TYP-07-20261219-3a6b6db.webm"]);
        var listed = (await store.ListAsync("SCH-TYP-06/case-", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        listed.Path.ShouldBe(Timeline);
        listed.Size.ShouldBe(2);
        (await store.ListAsync("SCH-TYP-06/case-SCH-TYP-07", TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await store.ListAsync("ACC-USR-01/", TestContext.Current.CancellationToken)).ShouldBeEmpty();

        await using var opened = await store.OpenAsync(Timeline, TestContext.Current.CancellationToken);
        (await new StreamReader(opened).ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe("{}");
        await Should.ThrowAsync<FileNotFoundException>(() => store.OpenAsync("SCH-TYP-06/missing.json", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PutAsync_OfAPathThatExists_IsAConflict_AndKeepsTheFile()
    {
        var store = new FolderRecordingStore(Root, files);
        await store.PutAsync(Timeline, Content("first"), "application/json", TestContext.Current.CancellationToken);

        var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync(Timeline, Content("second"), "application/json", TestContext.Current.CancellationToken));

        conflict.Path.ShouldBe(Timeline);
        files.File.ReadAllText(files.Path.Combine(Root, "SCH-TYP-06", "case-SCH-TYP-06-20261219-3a6b6db.timeline.json")).ShouldBe("first");
    }

    [Fact]
    public async Task PutAsync_ThatFails_RemovesTheFileItBegan()
    {
        var store = new FolderRecordingStore(Root, files);

        await Should.ThrowAsync<IOException>(() => store.PutAsync(Timeline, new FailingStream(), "application/json", TestContext.Current.CancellationToken));

        (await store.ListAsync(string.Empty, TestContext.Current.CancellationToken)).ShouldBeEmpty();
        files.AllFiles.ShouldBeEmpty();
    }

    // A process that ends during the copy leaves what is there at that moment: no file at the path, and nothing listed.
    [Fact]
    public async Task PutAsync_ShowsNoFile_UntilItIsWhole()
    {
        var store = new FolderRecordingStore(Root, files);
        var file = files.Path.Combine(Root, "SCH-TYP-06", "case-SCH-TYP-06-20261219-3a6b6db.timeline.json");
        IReadOnlyList<StoredFile>? listed = null;
        bool? exists = null;
        var content = new ActingStream("{}", async () =>
        {
            exists = files.File.Exists(file);
            listed = await store.ListAsync(string.Empty, TestContext.Current.CancellationToken);
            files.AllFiles.ShouldHaveSingleItem().ShouldEndWith(".partial");
        });

        await store.PutAsync(Timeline, content, "application/json", TestContext.Current.CancellationToken);

        exists.ShouldBe(false);
        listed.ShouldNotBeNull().ShouldBeEmpty();
        files.AllFiles.ShouldBe([file]);
        files.File.ReadAllText(file).ShouldBe("{}");
    }

    [Fact]
    public async Task ACancelledCall_DoesNothing()
    {
        var store = new FolderRecordingStore(Root, files);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => store.PutAsync(Timeline, Content("{}"), "application/json", cancellation.Token));
        files.AllDirectories.ShouldNotContain(directory => directory.Contains("SCH-TYP-06", StringComparison.Ordinal));

        await store.PutAsync(Timeline, Content("{}"), "application/json", TestContext.Current.CancellationToken);
        await Should.ThrowAsync<OperationCanceledException>(() => store.OpenAsync(Timeline, cancellation.Token));
    }

    [Fact]
    public async Task PutAsync_OfAPathThatAnotherWriteStoresMeanwhile_IsAConflict_AndKeepsItsFile()
    {
        var store = new FolderRecordingStore(Root, files);
        var content = new ActingStream("second", () => store.PutAsync(Timeline, Content("first"), "application/json", TestContext.Current.CancellationToken));

        var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync(Timeline, content, "application/json", TestContext.Current.CancellationToken));

        conflict.Path.ShouldBe(Timeline);
        var file = files.AllFiles.ShouldHaveSingleItem();
        files.File.ReadAllText(file).ShouldBe("first");
    }

    [Theory]
    [InlineData("../outside.webm")]
    [InlineData("/rooted.webm")]
    [InlineData("SCH-TYP-06//case.webm")]
    [InlineData(@"SCH-TYP-06\case.webm")]
    [InlineData("C:/case.webm")]
    public async Task Paths_ThatLeaveTheRoot_OrAreNotPaths_AreRefused(string path)
    {
        var store = new FolderRecordingStore(Root, files);

        await Should.ThrowAsync<ArgumentException>(() => store.PutAsync(path, Content("x"), "video/webm", TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => store.OpenAsync(path, TestContext.Current.CancellationToken));
        files.AllFiles.ShouldBeEmpty();
    }

    [Fact]
    public async Task RecordingStoreSets_SkipASetWhoseVideoIsThere()
    {
        var store = new FolderRecordingStore(Root, files);
        var baseName = RecordingSetName.Create("SCH-TYP-06", TestData.Start, "3a6b6db6fa59593bbec879394eb853051bc2180f");
        var artifacts = Artifacts("timeline.json", "recording.vtt", "recording.webm");

        var first = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", baseName, artifacts, Open, TestContext.Current.CancellationToken);
        var written = files.AllFiles.Count();
        var second = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", baseName, Artifacts("timeline.json", "recording.vtt", "recording.webm", "review.json"), Open, TestContext.Current.CancellationToken);

        first.Error.ShouldBeNull();
        first.AlreadyStored.ShouldBeFalse();
        first.Files.ShouldBe([$"SCH-TYP-06/{baseName}.vtt", $"SCH-TYP-06/{baseName}.timeline.json", $"SCH-TYP-06/{baseName}.webm"]);
        second.AlreadyStored.ShouldBeTrue();
        second.Files.ShouldBe(first.Files);
        files.AllFiles.Count().ShouldBe(written);

        var set = (await RecordingStoreSets.ListAsync(store, "Repository", "SCH-TYP-06", "SCH-TYP-06", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        set.Complete.ShouldBeTrue();
        set.BaseName.ShouldBe(baseName);
        set.Find(RecordingSetFiles.Timeline).ShouldNotBeNull().Locator.ShouldBe($"SCH-TYP-06/{baseName}.timeline.json");
    }

    [Fact]
    public async Task RecordingStoreSets_CompleteASetWithoutItsVideo_KeepingTheFilesThatAreThere()
    {
        var store = new FolderRecordingStore(Root, files);
        var baseName = RecordingSetName.Create("SCH-TYP-06", TestData.Start, "3a6b6db");
        await store.PutAsync($"SCH-TYP-06/{baseName}.timeline.json", Content("earlier"), "application/json", TestContext.Current.CancellationToken);

        var write = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", baseName, Artifacts("timeline.json", "recording.webm"), Open, TestContext.Current.CancellationToken);

        write.Error.ShouldBeNull();
        write.Files.ShouldBe([$"SCH-TYP-06/{baseName}.timeline.json", $"SCH-TYP-06/{baseName}.webm"]);
        files.File.ReadAllText(files.Path.Combine(Root, "SCH-TYP-06", $"{baseName}.timeline.json")).ShouldBe("earlier");
    }

    private static MemoryStream Content(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }

    private static TestArtifact[] Artifacts(params string[] names)
    {
        return [.. names.Select(name => new TestArtifact(name, $"/run/test/{name}", "application/octet-stream", ArtifactKind.Other, 4))];
    }

    private static Stream? Open(TestArtifact artifact)
    {
        return Content(artifact.Name);
    }

    // A content that runs an action once, when its copy starts: what else happens to the store during a write.
    private sealed class ActingStream(string text, Func<Task> action) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        private Func<Task>? once = action;

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref once, null) is { } act)
            {
                await act();
            }

            await base.CopyToAsync(destination, bufferSize, cancellationToken);
        }
    }

    // A stream that fails after its first read, as a broken upload source would.
    private sealed class FailingStream : Stream
    {
        private bool read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (read)
            {
                throw new IOException("The source broke.");
            }

            read = true;
            buffer[offset] = (byte)'{';
            return 1;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
