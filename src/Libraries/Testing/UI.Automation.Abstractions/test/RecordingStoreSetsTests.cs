using System.Text;

namespace _42.Testing.UI.Automation.Abstractions.UnitTests;

public sealed class RecordingStoreSetsTests
{
    private const string Folder = "SCH-TYP-06";

    private static readonly string BaseName = RecordingSetName.Create("SCH-TYP-06", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), "3a6b6db6fa59593bbec879394eb853051bc2180f");

    private readonly MemoryRecordingStore store = new();
    private readonly List<string> opened = [];

    [Fact]
    public async Task WriteAsync_PutsTheFilesOfTheSet_InOrder_TheVideoLast()
    {
        var artifacts = Artifacts("recording.webm", "review.json", "output.json", "timeline.json", "recording.srt", "chapters.vtt", "recording.vtt", "recording.cast", "input.json", "recording.log", "console.log", "trace.zip");

        var write = await RecordingStoreSets.WriteAsync(store, Folder, BaseName, artifacts, Open, TestContext.Current.CancellationToken);

        string[] suffixes = [".vtt", ".chapters.vtt", ".srt", ".timeline.json", ".input.json", ".output.json", ".cast", ".log", ".review.json", ".webm"];
        store.Puts.ShouldBe([.. suffixes.Select(suffix => $"{Folder}/{BaseName}{suffix}")]);
        write.BaseName.ShouldBe(BaseName);
        write.AlreadyStored.ShouldBeFalse();
        write.Error.ShouldBeNull();
        write.Files.ShouldBe(store.Puts);
        store.Text($"{Folder}/{BaseName}.timeline.json").ShouldBe("timeline.json");
        store.ContentType($"{Folder}/{BaseName}.webm").ShouldBe("video/webm");
        opened.ShouldNotContain("console.log");
    }

    [Fact]
    public async Task WriteAsync_SkipsASetWhoseVideoIsThere()
    {
        store.Add($"{Folder}/{BaseName}.timeline.json", "earlier");
        store.Add($"{Folder}/{BaseName}.webm", "earlier");

        var write = await RecordingStoreSets.WriteAsync(store, Folder, BaseName, Artifacts("timeline.json", "review.json", "recording.webm"), Open, TestContext.Current.CancellationToken);

        write.AlreadyStored.ShouldBeTrue();
        write.Files.ShouldBe([$"{Folder}/{BaseName}.timeline.json", $"{Folder}/{BaseName}.webm"]);
        store.Puts.ShouldBeEmpty();
        opened.ShouldBeEmpty();
    }

    [Fact]
    public async Task WriteAsync_CompletesASetWithoutItsVideo_AndAConflictIsNoOverwrite()
    {
        store.Add($"{Folder}/{BaseName}.timeline.json", "earlier");
        store.RaceOn = $"{Folder}/{BaseName}.review.json";

        var write = await RecordingStoreSets.WriteAsync(store, Folder, BaseName, Artifacts("timeline.json", "review.json", "recording.webm"), Open, TestContext.Current.CancellationToken);

        write.Error.ShouldBeNull();
        write.AlreadyStored.ShouldBeFalse();
        write.Files.ShouldBe([$"{Folder}/{BaseName}.timeline.json", $"{Folder}/{BaseName}.review.json", $"{Folder}/{BaseName}.webm"]);
        store.Puts.ShouldBe([$"{Folder}/{BaseName}.webm"]);
        store.Text($"{Folder}/{BaseName}.timeline.json").ShouldBe("earlier");
        store.Text($"{Folder}/{BaseName}.review.json").ShouldBe("theirs");
        opened.ShouldNotContain("timeline.json");
    }

    [Fact]
    public async Task WriteAsync_LeavesOutAMissingFile_AndStopsAtAFailure()
    {
        store.FailOn = $"{Folder}/{BaseName}.webm";

        var write = await RecordingStoreSets.WriteAsync(
            store,
            Folder,
            BaseName,
            Artifacts("recording.vtt", "timeline.json", "recording.webm"),
            artifact => artifact.Name == "recording.vtt" ? null : Open(artifact),
            TestContext.Current.CancellationToken);

        write.Files.ShouldBe([$"{Folder}/{BaseName}.timeline.json"]);
        write.Error.ShouldBe($"{BaseName}.webm: The store is full.");
        write.AlreadyStored.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_DisposesTheStream_EvenWhenTheStoreRejectsTheWrite(bool fails)
    {
        var path = $"{Folder}/{BaseName}.webm";
        store.FailOn = fails ? path : null;
        using var content = new MemoryStream([1, 2, 3]);

        var write = await RecordingStoreSets.WriteAsync(store, Folder, BaseName, Artifacts("recording.webm"), _ => content, TestContext.Current.CancellationToken);

        content.CanRead.ShouldBeFalse();
        if (fails)
        {
            write.Error.ShouldNotBeNull();
            write.Files.ShouldBeEmpty();
        }
        else
        {
            write.Error.ShouldBeNull();
            write.Files.ShouldBe([path]);
        }
    }

    [Fact]
    public async Task WriteAsync_RefusesABaseNameThatIsNotOneOfASet_AndAFolderThatIsNoPath()
    {
        await Should.ThrowAsync<ArgumentException>(() => RecordingStoreSets.WriteAsync(store, Folder, $"{BaseName}.webm", [], Open, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => RecordingStoreSets.WriteAsync(store, Folder, "recording", [], Open, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => RecordingStoreSets.WriteAsync(store, "../up", BaseName, [], Open, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => RecordingStoreSets.WriteAsync(store, "/", BaseName, [], Open, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => RecordingStoreSets.ListAsync(store, "Repository", "/", "SCH-TYP-06", TestContext.Current.CancellationToken));
        (await RecordingStoreSets.ListAsync(store, "Repository", string.Empty, "SCH-TYP-06", TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await RecordingStoreSets.ListAsync(store, "Repository", $"{Folder}/", "SCH-TYP-06", TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task WriteAsync_ThrowsOnCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => RecordingStoreSets.WriteAsync(new CancellingStore(), Folder, BaseName, Artifacts("recording.webm"), Open, cancellation.Token));
    }

    [Fact]
    public async Task ListAsync_GivesTheSetsOfTheCaseInItsFolder_NewestFirst_WithTheirPaths()
    {
        var older = RecordingSetName.Create("SCH-TYP-06", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero), "aaaaaaa");
        Add($"{Folder}/{older}.timeline.json", 1);
        Add($"{Folder}/{older}.webm", 2);
        Add($"{Folder}/{BaseName}.timeline.json", 3);
        Add($"{Folder}/{BaseName}.webm", 4);
        Add($"{Folder}/nested/{BaseName}.webm", 5);
        Add("SCH-TYP-06-A/case-SCH-TYP-06-A-20261219-bbbbbbb.webm", 6);
        Add($"{Folder}/readme.md", 7);

        var sets = await RecordingStoreSets.ListAsync(store, "Repository", Folder, "SCH-TYP-06", TestContext.Current.CancellationToken);

        sets.Select(set => set.BaseName).ShouldBe([BaseName, older]);
        sets[0].Complete.ShouldBeTrue();
        sets[0].System.ShouldBe("Repository");
        sets[0].Files.Select(file => file.Locator).ShouldBe([$"{Folder}/{BaseName}.timeline.json", $"{Folder}/{BaseName}.webm"]);
        sets[0].Files[0].Size.ShouldBe("content".Length);
    }

    private static TestArtifact[] Artifacts(params string[] names)
    {
        return [.. names.Select(name => new TestArtifact(name, $"/run/test/{name}", name.EndsWith(".webm", StringComparison.Ordinal) ? "video/webm" : "text/plain", ArtifactKind.Other, name.Length))];
    }

    private Stream? Open(TestArtifact artifact)
    {
        opened.Add(artifact.Name);
        return new MemoryStream(Encoding.UTF8.GetBytes(artifact.Name));
    }

    private void Add(string path, int minute)
    {
        store.Add(path, "content");
        store.Modified[path] = new DateTimeOffset(2026, 12, 19, 10, minute, 0, TimeSpan.Zero);
    }

    // A store whose listing honours the cancellation.
    private sealed class CancellingStore : IRecordingStore
    {
        public string Kind => "Cancelling";

        public Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<StoredFile>>([]);
        }

        public Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
