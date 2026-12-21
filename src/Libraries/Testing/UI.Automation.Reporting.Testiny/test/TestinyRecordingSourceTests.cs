using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Text;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests;

public sealed class TestinyRecordingSourceTests
{
    private readonly FakeTestiny testiny = new();

    [Fact]
    public async Task ListAsync_FindsTheBlobsOfTheCaseByName_AsTheFreshnessCheckDid()
    {
        await Source().ListAsync("12", TestContext.Current.CancellationToken);

        var find = testiny.To("POST", "blob/find").ShouldHaveSingleItem();
        find.Headers[TestinyClient.ApiKeyHeader].ShouldBe("secret-key");
        find.Json.GetProperty("filter").GetProperty("project_id").GetInt64().ShouldBe(42);
        find.Json.GetProperty("filter").GetProperty("filename").GetProperty("op").GetString().ShouldBe("like");
        find.Json.GetProperty("filter").GetProperty("filename").GetProperty("value").GetString().ShouldBe("case-12-%");
        find.Json.GetProperty("order")[0].GetProperty("column").GetString().ShouldBe("id");
        find.Json.GetProperty("order")[0].GetProperty("order").GetString().ShouldBe("desc");
        find.Json.GetProperty("pagination").GetProperty("limit").GetInt32().ShouldBe(TestinyRecordingSource.DefaultLimit);
        TestinyRecordingSource.DefaultLimit.ShouldBe(500);
    }

    [Fact]
    public async Task ListAsync_HasASetPerVariant_OfOneDayAndCommit()
    {
        testiny.AddBlob("case-12-20261219-2222222.webm", new byte[] { 1 });
        testiny.AddBlob("case-12-20261219-2222222-type.timeline.json", "{}");
        testiny.AddBlob("case-12-20261219-2222222-type.webm", new byte[] { 2 });
        testiny.AddBlob("case-12-20261219-2222222-two_words.webm", new byte[] { 3 });

        var sets = await Source().ListAsync("12", TestContext.Current.CancellationToken);

        sets.Select(set => (set.BaseName, set.Variant, set.Files.Count)).ShouldBe(
        [
            ("case-12-20261219-2222222-two_words", "two-words", 1),
            ("case-12-20261219-2222222-type", "type", 2),
            ("case-12-20261219-2222222", null, 1),
        ]);
    }

    [Fact]
    public async Task ListAsync_GroupsTheBlobsIntoSets_NewestFirst_CompleteWithTheVideo()
    {
        // The older set, complete; then a newer one of the next day without its video yet; a blob of another case and
        // one that names no set.
        testiny.AddBlob("case-12-20261218-1111111.vtt", "WEBVTT\n");
        testiny.AddBlob("case-12-20261218-1111111.timeline.json", "{}");
        var video = testiny.AddBlob("case-12-20261218-1111111.webm", new byte[] { 1, 2, 3, 4 });
        testiny.AddBlob("case-120-20261219-3333333.webm", new byte[] { 9 });
        testiny.AddBlob("case-12-notes.txt", "notes");
        var newer = testiny.AddBlob("case-12-20261219-2222222.timeline.json", "{}");
        testiny.AddBlob("case-12-20261219-2222222.vtt", "WEBVTT\n");

        var sets = await Source().ListAsync("12", TestContext.Current.CancellationToken);

        sets.Select(set => (set.System, set.CaseId, set.BaseName, set.Complete)).ShouldBe(
        [
            ("Testiny", "12", "case-12-20261219-2222222", false),
            ("Testiny", "12", "case-12-20261218-1111111", true),
        ]);
        sets[0].Date.ShouldBe(new DateOnly(2026, 12, 19));
        sets[0].Commit.ShouldBe("2222222");
        sets[0].Files.Select(file => file.Name).ShouldBe(["case-12-20261219-2222222.vtt", "case-12-20261219-2222222.timeline.json"]);
        sets[0].Find(RecordingSetFiles.Timeline).ShouldNotBeNull().Locator.ShouldBe($"{newer.Id}/{newer.BlobId}");
        sets[1].Files.Select(file => file.Suffix).ShouldBe([".vtt", ".timeline.json", ".webm"]);

        var webm = sets[1].Find(RecordingSetFiles.Video).ShouldNotBeNull();
        webm.Name.ShouldBe("case-12-20261218-1111111.webm");
        webm.Size.ShouldBe(4);
        webm.Locator.ShouldBe(TestinyRecordingSource.Locator(video.Id, video.BlobId));
    }

    [Fact]
    public async Task ListAsync_TakesTheDigitsOfAPrefixedId()
    {
        testiny.AddBlob("case-12-20261219-2222222.webm", new byte[] { 1 });

        var set = (await Source().ListAsync(" TC-12 ", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        set.CaseId.ShouldBe("12");
        set.Complete.ShouldBeTrue();
        testiny.To("POST", "blob/find").ShouldHaveSingleItem().Json.GetProperty("filter").GetProperty("filename").GetProperty("value").GetString().ShouldBe("case-12-%");
    }

    [Theory]
    [InlineData("SCH-TYP-06")]
    [InlineData("0")]
    [InlineData("")]
    public async Task ListAsync_HasNoSetsOfAnIdThatIsNotTestinys_WithoutARequest(string caseId)
    {
        var sets = await Source().ListAsync(caseId, TestContext.Current.CancellationToken);

        sets.ShouldBeEmpty();
        testiny.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListAsync_LeavesOutABlobWithoutItsIds()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path == "blob/find"
            ? Json("""{ "data": [ { "id": 7, "filename": "case-12-20261219-2222222.webm" }, { "id": 6, "filename": "case-12-20261219-2222222.vtt", "blob_id": "b6", "size": 12.0 } ] }""")
            : null);

        var set = (await Source().ListAsync("12", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        set.Complete.ShouldBeFalse();
        set.Files.ShouldHaveSingleItem().ShouldBe(new RecordingSetFile("case-12-20261219-2222222.vtt", ".vtt", 12, "6/b6"));
    }

    [Fact]
    public async Task ListAsync_ThrowsWhenTestinyRefuses()
    {
        testiny.Fail("POST", "blob/find", HttpStatusCode.Forbidden, body: """{ "message": "No access" }""");

        var exception = await Should.ThrowAsync<TestinyApiException>(() => Source().ListAsync("12", TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("No access");
    }

    [Fact]
    public async Task OpenAsync_ReadsTheFilesContent_BytesAsTheyAre()
    {
        byte[] bytes = [0x1A, 0x45, 0xDF, 0xA3, 0x00, 0xFF];
        testiny.AddBlob("case-12-20261219-2222222.webm", bytes, blobId: "f3c1e2");
        testiny.AddBlob("case-12-20261219-2222222.timeline.json", """{"test":{"sourceHash":"abc"}}""");
        var source = Source();
        var set = (await source.ListAsync("12", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        await using (var video = await source.OpenAsync(set.Find(RecordingSetFiles.Video)!, TestContext.Current.CancellationToken))
        {
            using var copy = new MemoryStream();
            await video.CopyToAsync(copy, TestContext.Current.CancellationToken);
            copy.ToArray().ShouldBe(bytes);
            video.CanWrite.ShouldBeFalse();
        }

        await using var timeline = await source.OpenAsync(set.Find(RecordingSetFiles.Timeline)!, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(timeline, Encoding.UTF8);
        (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe("""{"test":{"sourceHash":"abc"}}""");

        var raw = testiny.To("GET", "blob/raw/").Select(request => request.Path).ToList();
        raw.ShouldBe([$"blob/raw/{testiny.Blobs[0].Id}/f3c1e2", $"blob/raw/{testiny.Blobs[1].Id}/{testiny.Blobs[1].BlobId}"]);
        testiny.To("GET", "blob/raw/").ShouldAllBe(request => request.Headers[TestinyClient.ApiKeyHeader] == "secret-key");
    }

    [Fact]
    public async Task OpenAsync_ThrowsForABlobThatIsGone()
    {
        var file = new RecordingSetFile("case-12-20261219-2222222.webm", ".webm", 4, "77/missing");

        await Should.ThrowAsync<TestinyApiException>(() => Source().OpenAsync(file, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("77")]
    [InlineData("77/")]
    [InlineData("/b1")]
    [InlineData("x7/b1")]
    [InlineData("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm")]
    public async Task OpenAsync_RefusesALocatorThatIsNotTestinys(string locator)
    {
        var file = new RecordingSetFile("case-12-20261219-2222222.webm", ".webm", 4, locator);

        var exception = await Should.ThrowAsync<ArgumentException>(() => Source().OpenAsync(file, TestContext.Current.CancellationToken));

        exception.ParamName.ShouldBe("file");
        testiny.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListAsync_ReadsBackASetThePublisherPublished_InTheSameOrder()
    {
        var options = Options();
        var files = new MockFileSystem();
        var artifacts = new List<TestArtifact>();
        foreach (var kind in RecordingSetFiles.All)
        {
            files.AddFile($"/run/test/{kind.Artifact}", new MockFileData(kind.Artifact));
            artifacts.Add(new TestArtifact(kind.Artifact, $"/run/test/{kind.Artifact}", "application/octet-stream", ArtifactKind.Other, kind.Artifact.Length));
        }

        var publisher = new TestinyRecordingPublisher(new TestinyClient(new HttpClient(testiny), options), options, files);

        // Recorded at 00:30 of the 20th in its own offset, 23:30 of the 19th in UTC: the set is named by its own day.
        var submission = new RecordingSubmission(TestData.Test("Bulk", new TestCaseLink("TC-12", null)), "3a6b6db6fa59593bbec879394eb853051bc2180f", new DateTimeOffset(2026, 12, 20, 0, 30, 0, TimeSpan.FromHours(1)), artifacts);
        var publication = (await publisher.PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        var source = Source();
        var set = (await source.ListAsync("12", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        set.BaseName.ShouldBe("case-12-20261220-3a6b6db");
        set.Complete.ShouldBeTrue();
        set.Files.Select(file => file.Name).ShouldBe(publication.Files);
        set.Files.Select(file => file.Suffix).ShouldBe(RecordingSetFiles.All.Select(kind => kind.Suffix));

        await using var review = await source.OpenAsync(set.Find(RecordingSetFiles.Review)!, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(review, Encoding.UTF8);
        (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe("review.json");
    }

    private static TestinyOptions Options()
    {
        return new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42 };
    }

    private static HttpResponseMessage Json(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private TestinyRecordingSource Source()
    {
        var options = Options();
        return new TestinyRecordingSource(new TestinyClient(new HttpClient(testiny), options), options);
    }
}
