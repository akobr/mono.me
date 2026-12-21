using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests;

public sealed class TestinyRecordingPublisherTests
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTestiny testiny = new();
    private readonly MockFileSystem files = new();
    private readonly List<string> existing = [];
    private long nextBlob = 900;

    public TestinyRecordingPublisherTests()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request switch
        {
            { Method: "POST", Path: "blob/find" } => Json(new JsonObject
            {
                ["data"] = new JsonArray([.. existing.Select(name => (JsonNode)new JsonObject { ["id"] = nextBlob++, ["filename"] = name, ["blob_id"] = "b" })]),
            }),
            { Method: "POST" } when request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal) => Json(new JsonObject
            {
                ["id"] = nextBlob++,
                ["filename"] = request.Query["filename"],
                ["title"] = request.Query["title"],
                ["blob_id"] = "blob",
            }),
            _ => null,
        });
    }

    [Fact]
    public async Task PublishAsync_UploadsTheSetToEachTestinyCase_TheVideoLast()
    {
        var submission = Submission(new TestCaseLink("2", null), new TestCaseLink("18", "Testiny"), new TestCaseLink("TC-9", "TestRail"));

        var publications = await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken);

        publications.Select(item => (item.CaseId, item.Title, item.AlreadyPublished)).ShouldBe(
        [
            ("2", "Recording 2026-12-03 3a6b6db", false),
            ("18", "Recording 2026-12-03 3a6b6db", false),
        ]);
        publications[0].Files.ShouldBe(
        [
            "case-2-20261203-3a6b6db.vtt",
            "case-2-20261203-3a6b6db.chapters.vtt",
            "case-2-20261203-3a6b6db.srt",
            "case-2-20261203-3a6b6db.timeline.json",
            "case-2-20261203-3a6b6db.review.json",
            "case-2-20261203-3a6b6db.webm",
        ]);

        var uploads = testiny.Requests.Where(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal)).ToList();
        uploads.Count.ShouldBe(12);
        uploads[0].Path.ShouldBe("testcase/upload-attachment/2");
        uploads[0].Query["title"].ShouldBe("Recording 2026-12-03 3a6b6db · captions (WebVTT)");
        uploads[0].Query["mime_type"].ShouldBe("text/vtt");
        uploads[0].Text.ShouldBe("WEBVTT\n");
        uploads[4].Query["title"].ShouldBe("Recording 2026-12-03 3a6b6db · QA review");
        uploads[4].Query["mime_type"].ShouldBe("application/json");
        uploads[5].Query["title"].ShouldBe("Recording 2026-12-03 3a6b6db · video");
        uploads[5].Query["mime_type"].ShouldBe("video/webm");
        uploads[6].Path.ShouldBe("testcase/upload-attachment/18");

        var find = testiny.Requests.First(request => request.Path == "blob/find");
        find.Json.GetProperty("filter").GetProperty("project_id").GetInt64().ShouldBe(42);
        find.Json.GetProperty("filter").GetProperty("filename").GetProperty("op").GetString().ShouldBe("like");
        find.Json.GetProperty("filter").GetProperty("filename").GetProperty("value").GetString().ShouldBe("case-2-20261203-3a6b6db.%");
    }

    [Fact]
    public async Task PublishAsync_NamesTitlesAndOrdersEveryFileOfASet_AsBefore()
    {
        // The names, the labels and the order as the publisher had them before the set's naming moved to Abstractions.
        string[] names = ["recording.webm", "review.json", "recording.log", "recording.cast", "timeline.json", "recording.srt", "chapters.vtt", "recording.vtt", "console.log"];
        foreach (var name in names)
        {
            files.AddFile($"/run/all/{name}", new MockFileData(name));
        }

        var artifacts = names.Select(name => new TestArtifact(name, $"/run/all/{name}", "application/octet-stream", ArtifactKind.Other, name.Length)).ToList();
        var submission = new RecordingSubmission(TestData.Test("All", new TestCaseLink("TC-7", null)), "3a6b6db6fa59593bbec879394eb853051bc2180f", RecordedAt, artifacts);

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.CaseId.ShouldBe("7");
        publication.Files.ShouldBe(
        [
            "case-7-20261203-3a6b6db.vtt",
            "case-7-20261203-3a6b6db.chapters.vtt",
            "case-7-20261203-3a6b6db.srt",
            "case-7-20261203-3a6b6db.timeline.json",
            "case-7-20261203-3a6b6db.cast",
            "case-7-20261203-3a6b6db.log",
            "case-7-20261203-3a6b6db.review.json",
            "case-7-20261203-3a6b6db.webm",
        ]);

        var uploads = testiny.Requests.Where(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal)).ToList();
        uploads.ShouldAllBe(request => request.Path == "testcase/upload-attachment/7");
        uploads.Select(request => request.Query["filename"]).ShouldBe(publication.Files);
        uploads.Select(request => request.Query["title"]).ShouldBe(
        [
            "Recording 2026-12-03 3a6b6db · captions (WebVTT)",
            "Recording 2026-12-03 3a6b6db · chapters (WebVTT)",
            "Recording 2026-12-03 3a6b6db · captions (SRT)",
            "Recording 2026-12-03 3a6b6db · timeline",
            "Recording 2026-12-03 3a6b6db · terminal (asciicast)",
            "Recording 2026-12-03 3a6b6db · log",
            "Recording 2026-12-03 3a6b6db · QA review",
            "Recording 2026-12-03 3a6b6db · video",
        ]);
        uploads.Select(request => request.Text).ShouldBe(["recording.vtt", "chapters.vtt", "recording.srt", "timeline.json", "recording.cast", "recording.log", "review.json", "recording.webm"]);
    }

    [Fact]
    public async Task PublishAsync_OfAVariant_NamesAndTitlesItsOwnSet()
    {
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "two-words" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.Title.ShouldBe("Recording 2026-12-03 3a6b6db (two-words)");
        publication.Files.ShouldBe(
        [
            "case-2-20261203-3a6b6db-two_words.vtt",
            "case-2-20261203-3a6b6db-two_words.chapters.vtt",
            "case-2-20261203-3a6b6db-two_words.srt",
            "case-2-20261203-3a6b6db-two_words.timeline.json",
            "case-2-20261203-3a6b6db-two_words.review.json",
            "case-2-20261203-3a6b6db-two_words.webm",
        ]);
        var uploads = testiny.Requests.Where(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal)).ToList();
        uploads.Select(request => request.Query["filename"]).ShouldBe(publication.Files);
        uploads[^1].Query["title"].ShouldBe("Recording 2026-12-03 3a6b6db (two-words) · video");
        testiny.Requests.First(request => request.Path == "blob/find")
            .Json.GetProperty("filter").GetProperty("filename").GetProperty("value").GetString().ShouldBe("case-2-20261203-3a6b6db-two_words.%");
    }

    // Testiny's like may read '_' as any character, so its search for two_words can also find twoxwords: such a file, and
    // one of the set without a variant, is not taken for a file of the set.
    [Fact]
    public async Task PublishAsync_TakesOnlyTheFilesOfItsOwnSet_FromTheListing()
    {
        existing.AddRange(["case-2-20261203-3a6b6db-twoxwords.webm", "case-2-20261203-3a6b6db.webm", "case-2-20261203-3a6b6db-two_words.vtt"]);
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "two-words" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.AlreadyPublished.ShouldBeFalse();
        publication.Files.ShouldAllBe(file => file.StartsWith("case-2-20261203-3a6b6db-two_words.", StringComparison.Ordinal));
        publication.Files.Count.ShouldBe(6);
        testiny.Requests.Where(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal))
            .Select(request => request.Query["filename"])
            .ShouldBe(
            [
                "case-2-20261203-3a6b6db-two_words.chapters.vtt",
                "case-2-20261203-3a6b6db-two_words.srt",
                "case-2-20261203-3a6b6db-two_words.timeline.json",
                "case-2-20261203-3a6b6db-two_words.review.json",
                "case-2-20261203-3a6b6db-two_words.webm",
            ]);
    }

    [Fact]
    public async Task PublishAsync_OfASetWhoseVideoIsThere_ListsOnlyTheFilesOfThatSet()
    {
        existing.AddRange(["case-2-20261203-3a6b6db-typex.webm", "case-2-20261203-3a6b6db-type.vtt", "case-2-20261203-3a6b6db-type.webm"]);
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "type" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.AlreadyPublished.ShouldBeTrue();
        publication.Files.ShouldBe(["case-2-20261203-3a6b6db-type.vtt", "case-2-20261203-3a6b6db-type.webm"]);
    }

    [Fact]
    public async Task PublishAsync_IsAnErrorOfEachCase_WhenTheCommitCannotNameASet()
    {
        var submission = Submission(new TestCaseLink("2", null)) with { Commit = "v1.2-rc" };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.CaseId.ShouldBe("2");
        publication.Files.ShouldBeEmpty();
        publication.Error.ShouldNotBeNull().ShouldContain("'v1.2-rc' cannot name a recording set");
        testiny.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task PublishAsync_DoesNotUploadASetWhoseVideoIsThereAlready()
    {
        existing.AddRange(["case-2-20261203-3a6b6db.vtt", "case-2-20261203-3a6b6db.webm"]);

        var publications = await Publisher().PublishAsync(Submission(new TestCaseLink("2", null)), TestContext.Current.CancellationToken);

        publications.ShouldHaveSingleItem().AlreadyPublished.ShouldBeTrue();
        testiny.Requests.ShouldNotContain(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishAsync_CompletesASetWithoutItsVideo_SkippingTheFilesThereAlready()
    {
        existing.AddRange(["case-2-20261203-3a6b6db.vtt", "case-2-20261203-3a6b6db.srt"]);

        var publications = await Publisher().PublishAsync(Submission(new TestCaseLink("2", null)), TestContext.Current.CancellationToken);

        publications.ShouldHaveSingleItem().AlreadyPublished.ShouldBeFalse();
        publications[0].Files.Count.ShouldBe(6);
        testiny.Requests.Where(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal))
            .Select(request => request.Query["filename"])
            .ShouldBe(["case-2-20261203-3a6b6db.chapters.vtt", "case-2-20261203-3a6b6db.timeline.json", "case-2-20261203-3a6b6db.review.json", "case-2-20261203-3a6b6db.webm"]);
    }

    [Fact]
    public async Task PublishAsync_KeepsTheCasesThatWerePublished_WhenALaterCaseFails()
    {
        var upload = testiny.Intercept!;
        testiny.Intercept = (request, token) => request.Path == "testcase/upload-attachment/18"
            ? Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{}", Encoding.UTF8, "application/json") })
            : upload(request, token);

        var publications = await Publisher().PublishAsync(Submission(new TestCaseLink("2", null), new TestCaseLink("18", null)), TestContext.Current.CancellationToken);

        publications.Select(item => (item.CaseId, item.Error is null)).ShouldBe([("2", true), ("18", false)]);
        publications[0].Files.Count.ShouldBe(6);
        publications[1].Files.ShouldBeEmpty();
        publications[1].Error.ShouldStartWith("case-18-20261203-3a6b6db.vtt: ");
    }

    [Fact]
    public async Task PublishAsync_LeavesOutAFileLargerThanTheLimit()
    {
        var publisher = Publisher(maxBytes: 100);
        files.AddFile("/run/test/recording.webm", new MockFileData(new byte[101]));

        var publications = await publisher.PublishAsync(Submission(new TestCaseLink("2", null)), TestContext.Current.CancellationToken);

        publications.ShouldHaveSingleItem().Files.ShouldNotContain("case-2-20261203-3a6b6db.webm");
        publications[0].Files.Count.ShouldBe(5);
    }

    [Fact]
    public void CreateRecordingPublisher_ValidatesTheSection()
    {
        var section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "1" }).Build().GetSection("Reporting:Testiny");

        Should.Throw<InvalidOperationException>(() => TestinyReporterProvider.Instance.CreateRecordingPublisher(new EmptyServices(), section)).Message.ShouldContain("ApiKey is empty");
    }

    [Theory]
    [InlineData("3a6b6db6fa59593bbec879394eb853051bc2180f", "case-2-20261203-3a6b6db")]
    [InlineData("local", "case-2-20261203-local")]
    public void BaseName_HasTheCaseTheDayAndTheShortCommit(string commit, string expected)
    {
        TestinyRecordingPublisher.BaseName(2, RecordedAt, commit).ShouldBe(expected);
        RecordingSetName.Create("2", RecordedAt, commit).ShouldBe(expected);
    }

    [Fact]
    public void BaseName_OfAVariant_EndsWithItsName_ItsDashesWrittenAsUnderscores()
    {
        TestinyRecordingPublisher.BaseName(2, RecordedAt, "3a6b6db6fa59593bbec879394eb853051bc2180f", "two-words").ShouldBe("case-2-20261203-3a6b6db-two_words");
        TestinyRecordingPublisher.BaseName(2, RecordedAt, "3a6b6db", "type").ShouldBe("case-2-20261203-3a6b6db-type");
        Should.Throw<ArgumentException>(() => TestinyRecordingPublisher.BaseName(2, RecordedAt, "3a6b6db", "two_words")).ParamName.ShouldBe("variant");
    }

    [Fact]
    public void BaseName_HasTheDayOfTheRecordingInItsOwnOffset()
    {
        // 00:30 of the 4th at +01:00 is 23:30 of the 3rd in UTC.
        TestinyRecordingPublisher.BaseName(2, new DateTimeOffset(2026, 12, 4, 0, 30, 0, TimeSpan.FromHours(1)), "3a6b6db").ShouldBe("case-2-20261204-3a6b6db");
    }

    [Theory]
    [InlineData("")]
    [InlineData("v1.2-rc")]
    public void BaseName_RefusesACommitThatCannotNameASet(string commit)
    {
        Should.Throw<ArgumentException>(() => TestinyRecordingPublisher.BaseName(2, RecordedAt, commit)).ParamName.ShouldBe("commit");
    }

    private TestinyRecordingPublisher Publisher(long maxBytes = TestinyOptions.DefaultMaxAttachmentBytes)
    {
        var options = new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42, MaxAttachmentBytes = maxBytes };
        return new TestinyRecordingPublisher(new TestinyClient(new HttpClient(testiny), options), options, files);
    }

    private RecordingSubmission Submission(params TestCaseLink[] cases)
    {
        string[] names = ["recording.webm", "recording.vtt", "chapters.vtt", "recording.srt", "timeline.json", "review.json", "console.log"];
        foreach (var name in names.Where(name => !files.FileExists($"/run/test/{name}")))
        {
            files.AddFile($"/run/test/{name}", new MockFileData(name.EndsWith(".vtt", StringComparison.Ordinal) ? "WEBVTT\n" : "content"));
        }

        var artifacts = names.Select(name => new TestArtifact(
            name,
            $"/run/test/{name}",
            name switch
            {
                "recording.webm" => "video/webm",
                "timeline.json" or "review.json" => "application/json",
                "recording.srt" => "application/x-subrip",
                "console.log" => "text/plain",
                _ => "text/vtt",
            },
            name switch
            {
                "recording.webm" => ArtifactKind.Video,
                "timeline.json" => ArtifactKind.Timeline,
                "review.json" => ArtifactKind.Review,
                "console.log" => ArtifactKind.ConsoleLog,
                _ => ArtifactKind.Subtitles,
            },
            7)).ToList();
        return new RecordingSubmission(TestData.Test("Bulk", cases), "3a6b6db6fa59593bbec879394eb853051bc2180f", RecordedAt, artifacts);
    }

    private static HttpResponseMessage Json(JsonNode node)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return null;
        }
    }
}
