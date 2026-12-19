using System.Text;
using _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;
using Azure;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests;

public sealed class AzureBlobRecordingStoreTests
{
    private const string Container = "recordings";

    private static readonly string BaseName = RecordingSetName.Create("SCH-TYP-06", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), "3a6b6db6fa59593bbec879394eb853051bc2180f");

    private readonly FakeBlobService service = new(Container);

    [Fact]
    public async Task PutAsync_PutsABlockBlob_WithIfNoneMatchStar_AndItsContentType()
    {
        var store = Stores.Store(service);

        await store.PutAsync($"SCH-TYP-06/{BaseName}.webm", Text("the video"), "video/webm", TestContext.Current.CancellationToken);

        var put = service.Requests.ShouldHaveSingleItem();
        put.Method.ShouldBe("PUT");
        put.Uri.AbsolutePath.ShouldBe($"/{Container}/SCH-TYP-06/{BaseName}.webm");
        put.Header("If-None-Match").ShouldBe("*");
        put.Header("x-ms-blob-type").ShouldBe("BlockBlob");
        put.Header("x-ms-blob-content-type").ShouldBe("video/webm");
        put.Header("Authorization").ShouldBe($"Bearer {FakeCredential.Token}");
        service.Find(Container, $"SCH-TYP-06/{BaseName}.webm").ShouldNotBeNull().Text.ShouldBe("the video");
    }

    [Fact]
    public async Task PutAsync_WithoutAContentType_SetsNone()
    {
        var store = Stores.Store(service);

        await store.PutAsync("SCH-TYP-06/notes.txt", Text("notes"), " ", TestContext.Current.CancellationToken);

        service.Requests.ShouldHaveSingleItem().Header("x-ms-blob-content-type").ShouldBeNull();
        service.Find(Container, "SCH-TYP-06/notes.txt").ShouldNotBeNull().ContentType.ShouldBeNull();
    }

    [Fact]
    public async Task PutAsync_OfABlobThatExists_IsAConflict_AndKeepsTheBlob()
    {
        service.Add(Container, $"SCH-TYP-06/{BaseName}.webm", "earlier");
        var store = Stores.Store(service);

        var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync($"SCH-TYP-06/{BaseName}.webm", Text("later"), "video/webm", TestContext.Current.CancellationToken));

        conflict.Path.ShouldBe($"SCH-TYP-06/{BaseName}.webm");
        conflict.InnerException.ShouldBeOfType<RequestFailedException>().Status.ShouldBe(409);
        service.Find(Container, $"SCH-TYP-06/{BaseName}.webm").ShouldNotBeNull().Text.ShouldBe("earlier");
    }

    [Fact]
    public async Task PutAsync_AFailedCondition_IsAConflict()
    {
        service.PutError = (412, "ConditionNotMet");
        var store = Stores.Store(service);

        var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync($"SCH-TYP-06/{BaseName}.webm", Text("later"), "video/webm", TestContext.Current.CancellationToken));

        conflict.InnerException.ShouldBeOfType<RequestFailedException>().ErrorCode.ShouldBe("ConditionNotMet");
    }

    // Another 409 or 412 of a put stores nothing, so it is a failure, never a conflict that counts the file as kept.
    [Theory]
    [InlineData(409, "ContainerBeingDeleted")]
    [InlineData(409, "ContainerDisabled")]
    [InlineData(412, "LeaseIdMissing")]
    public async Task PutAsync_AnotherRefusal_IsAFailure_NotAConflict(int status, string code)
    {
        service.PutError = (status, code);
        var store = Stores.Store(service);

        var failure = await Should.ThrowAsync<RequestFailedException>(() => store.PutAsync($"SCH-TYP-06/{BaseName}.webm", Text("later"), "video/webm", TestContext.Current.CancellationToken));

        failure.Status.ShouldBe(status);
        failure.ErrorCode.ShouldBe(code);
    }

    [Fact]
    public async Task WriteAsync_OfASet_IntoAContainerBeingDeleted_IsAnError_WithNoFileWritten()
    {
        service.PutError = (409, "ContainerBeingDeleted");
        var store = Stores.Store(service);
        var artifacts = new[] { new TestArtifact("timeline.json", "artifacts/timeline.json", "application/json", ArtifactKind.Timeline, 2) };

        var write = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", BaseName, artifacts, _ => Text("{}"), TestContext.Current.CancellationToken);

        write.Error.ShouldNotBeNull().ShouldContain(".timeline.json");
        write.Files.ShouldBeEmpty();
        write.AlreadyStored.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("SCH-TYP-06//case.webm")]
    [InlineData("SCH-TYP-06/../case.webm")]
    [InlineData("SCH-TYP-06\\case.webm")]
    public async Task PutAsync_RefusesAPathThatIsNotOneOfAStore(string path)
    {
        var store = Stores.Store(service);

        await Should.ThrowAsync<ArgumentException>(() => store.PutAsync(path, Text("x"), "text/plain", TestContext.Current.CancellationToken));

        service.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListAsync_ListsTheBlobsOfThePrefix_ByPath_WithTheirSizes()
    {
        service.Add(Container, $"SCH-TYP-06/{BaseName}.webm", "video");
        service.Add(Container, $"SCH-TYP-06/{BaseName}.timeline.json", "{}");
        service.Add(Container, "SCH-TYP-06-A/case-SCH-TYP-06-A-20261219-bbbbbbb.webm", "other case");
        service.Add(Container, "ACC-06/case-ACC-06-20261219-ccccccc.webm", "other case");
        var store = Stores.Store(service);

        var files = await store.ListAsync("SCH-TYP-06/case-", TestContext.Current.CancellationToken);

        files.Select(file => file.Path).ShouldBe([$"SCH-TYP-06/{BaseName}.timeline.json", $"SCH-TYP-06/{BaseName}.webm"]);
        files.Select(file => file.Size).ShouldBe([2L, 5L]);
        files[0].LastModified.ShouldBe(service.Find(Container, $"SCH-TYP-06/{BaseName}.timeline.json")!.LastModified);

        var list = service.Requests.ShouldHaveSingleItem();
        list.Method.ShouldBe("GET");
        list.Uri.AbsolutePath.ShouldBe($"/{Container}");
        list.Query("restype").ShouldBe("container");
        list.Query("comp").ShouldBe("list");
        list.Query("prefix").ShouldBe("SCH-TYP-06/case-");
    }

    [Fact]
    public async Task ListAsync_FollowsEveryPage()
    {
        service.PageSize = 2;
        string[] names = ["a.webm", "b.webm", "c.webm", "d.webm", "e.webm"];
        foreach (var name in names)
        {
            service.Add(Container, $"SCH-TYP-06/{name}", name);
        }

        var store = Stores.Store(service);

        var files = await store.ListAsync("SCH-TYP-06/", TestContext.Current.CancellationToken);

        files.Select(file => file.Path).ShouldBe([.. names.Select(name => $"SCH-TYP-06/{name}")]);
        service.Requests.Count.ShouldBe(3);
        service.Requests[0].Query("marker").ShouldBeNull();
        service.Requests[1].Query("marker").ShouldBe("SCH-TYP-06/c.webm");
        service.Requests[2].Query("marker").ShouldBe("SCH-TYP-06/e.webm");
    }

    [Fact]
    public async Task ListAsync_OfAnEmptyPrefix_ListsEveryFile_AndLeavesOutWhatIsNoPathOfAStore()
    {
        service.Add(Container, "SCH-TYP-06", string.Empty, contentType: null, metadata: new Dictionary<string, string> { ["hdi_isfolder"] = "true" });
        service.Add(Container, $"SCH-TYP-06/{BaseName}.webm", "video");
        service.Add(Container, "SCH-TYP-06//double-slash.webm", "x");
        service.Add(Container, "SCH-TYP-06\\backslash.webm", "x");
        service.Add(Container, "notes.txt", "notes");
        var store = Stores.Store(service);

        var files = await store.ListAsync(string.Empty, TestContext.Current.CancellationToken);

        files.Select(file => file.Path).ShouldBe([$"SCH-TYP-06/{BaseName}.webm", "notes.txt"]);
        var list = service.Requests.ShouldHaveSingleItem();
        list.Query("prefix").ShouldBeNull();
        list.Query("include").ShouldBe("metadata", StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task ListAsync_RefusesAPrefixThatIsNotOneOfAStore()
    {
        var store = Stores.Store(service);

        await Should.ThrowAsync<ArgumentException>(() => store.ListAsync("../", TestContext.Current.CancellationToken));

        service.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task OpenAsync_ReadsTheBlob()
    {
        service.Add(Container, $"SCH-TYP-06/{BaseName}.timeline.json", "{\"steps\":[]}", "application/json");
        var store = Stores.Store(service);

        await using var content = await store.OpenAsync($"SCH-TYP-06/{BaseName}.timeline.json", TestContext.Current.CancellationToken);
        using var reader = new StreamReader(content);

        (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe("{\"steps\":[]}");
        var get = service.Requests.ShouldHaveSingleItem();
        get.Method.ShouldBe("GET");
        get.Uri.AbsolutePath.ShouldBe($"/{Container}/SCH-TYP-06/{BaseName}.timeline.json");
    }

    [Fact]
    public async Task OpenAsync_OfABlobThatIsNotThere_ThrowsFileNotFound()
    {
        var store = Stores.Store(service);

        var missing = await Should.ThrowAsync<FileNotFoundException>(() => store.OpenAsync("SCH-TYP-06/missing.webm", TestContext.Current.CancellationToken));

        missing.FileName.ShouldBe("SCH-TYP-06/missing.webm");
        missing.Message.ShouldContain("SCH-TYP-06/missing.webm");
    }

    [Fact]
    public async Task AMissingContainer_NamesTheContainer_WithoutItsSas()
    {
        var store = Stores.Store(service, $"{FakeBlobService.Endpoint}/missing?sv=2025-11-05&sp=rl&sig=c2VjcmV0LXNpZ25hdHVyZQ%3D%3D");
        var cancellationToken = TestContext.Current.CancellationToken;

        var listing = await Should.ThrowAsync<InvalidOperationException>(() => store.ListAsync("SCH-TYP-06/", cancellationToken));
        var put = await Should.ThrowAsync<InvalidOperationException>(() => store.PutAsync("SCH-TYP-06/case.webm", Text("x"), "video/webm", cancellationToken));
        var open = await Should.ThrowAsync<InvalidOperationException>(() => store.OpenAsync("SCH-TYP-06/case.webm", cancellationToken));

        store.Location.ShouldBe($"{FakeBlobService.Endpoint}/missing");
        foreach (var exception in new[] { listing, put, open })
        {
            exception.Message.ShouldBe($"The container {FakeBlobService.Endpoint}/missing of the recording store does not exist; the store does not create it.");
            exception.Message.ShouldNotContain("sig");
        }
    }

    [Fact]
    public async Task RecordingStoreSets_WriteASetInOrder_TheVideoLast_AndSkipItOnceItsVideoIsThere()
    {
        var store = Stores.Store(service);
        TestArtifact[] artifacts =
        [
            new("recording.webm", "/run/recording.webm", "video/webm", ArtifactKind.Video, 5),
            new("timeline.json", "/run/timeline.json", "application/json", ArtifactKind.Timeline, 2),
            new("recording.vtt", "/run/recording.vtt", "text/vtt", ArtifactKind.Subtitles, 3),
        ];

        var first = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", BaseName, artifacts, artifact => Text(artifact.Name), TestContext.Current.CancellationToken);
        var second = await RecordingStoreSets.WriteAsync(store, "SCH-TYP-06", BaseName, artifacts, artifact => Text(artifact.Name), TestContext.Current.CancellationToken);
        var sets = await RecordingStoreSets.ListAsync(store, "Repository", "SCH-TYP-06", "SCH-TYP-06", TestContext.Current.CancellationToken);

        first.Error.ShouldBeNull();
        service.Requests.Where(request => request.Method == "PUT").Select(request => request.BlobName)
            .ShouldBe([$"SCH-TYP-06/{BaseName}.vtt", $"SCH-TYP-06/{BaseName}.timeline.json", $"SCH-TYP-06/{BaseName}.webm"]);
        second.AlreadyStored.ShouldBeTrue();
        second.Files.ShouldBe(first.Files);
        var set = sets.ShouldHaveSingleItem();
        set.BaseName.ShouldBe(BaseName);
        set.Complete.ShouldBeTrue();
        set.Files.Select(file => file.Locator).ShouldBe(first.Files);
    }

    private static MemoryStream Text(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }
}
