using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests;

public sealed class TestinyRecordingPublisherTests
{
    private const string Set = "case-2-20261203-3a6b6db";
    private const string UploadPath = "testcase/upload-attachment/2";

    // The answers of a gateway that gave up waiting for Testiny, which may have done the work, and of a refusal before it.
    private const HttpStatusCode Lost = HttpStatusCode.GatewayTimeout;
    private const HttpStatusCode Refused = HttpStatusCode.ServiceUnavailable;

    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTestiny testiny = new();
    private readonly SkippingTimeProvider time = new();
    private readonly FakeTimeProvider requestTime = new();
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

    // Testiny's like may read '_' as any character, so its search for two_words can also find twoxwords. The set's video is
    // there, so the answer lists the files of the set: not that file, one of a variant whose name starts with two_words,
    // or one of the set without a variant.
    [Fact]
    public async Task PublishAsync_TakesOnlyTheFilesOfItsOwnSet_FromTheListing()
    {
        existing.AddRange(
        [
            "case-2-20261203-3a6b6db-twoxwords.webm",
            "case-2-20261203-3a6b6db-two_wordsx.webm",
            "case-2-20261203-3a6b6db.webm",
            "case-2-20261203-3a6b6db-two_words.vtt",
            "case-2-20261203-3a6b6db-two_words.webm",
        ]);
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "two-words" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.AlreadyPublished.ShouldBeTrue();
        publication.Files.ShouldBe(["case-2-20261203-3a6b6db-two_words.vtt", "case-2-20261203-3a6b6db-two_words.webm"]);
        testiny.Requests.ShouldNotContain(request => request.Path.StartsWith("testcase/upload-attachment/", StringComparison.Ordinal));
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

    // The incident of the spec: Testiny stored review.json at once, and its answer did not come within the 30 s.
    [Fact]
    public async Task PublishAsync_AnUploadWithoutAnAnswer_WhoseFileArrived_IsNotSentAgain_AndTheSetGoesOn()
    {
        testiny.Intercept = (request, token) =>
        {
            if (request.Path == UploadPath && request.Query["filename"] == $"{Set}.review.json")
            {
                testiny.AddBlob($"{Set}.review.json", request.Body);
                requestTime.Advance(TimeSpan.FromSeconds(31));
                token.ThrowIfCancellationRequested();
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.AlreadyPublished.ShouldBeFalse();
        publication.Files.ShouldBe([$"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.srt", $"{Set}.timeline.json", $"{Set}.review.json", $"{Set}.webm"]);
        testiny.Blobs.Select(blob => blob.FileName).ShouldBe(publication.Files);
        Uploads().ShouldBe(publication.Files);
        LookUps().ShouldBe(2);
        time.Waits.ShouldBeEmpty();
    }

    [Fact]
    public async Task PublishAsync_ALostUpload_IsLookedUpAgain_BecauseItsFileMayArriveLater()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);
        testiny.Intercept = (request, _) =>
        {
            // The look-ups are the one of the set and those of the lost file; the video is there from its third on.
            if (request.Path == "blob/find" && LookUps() == 4)
            {
                testiny.AddBlob($"{Set}.webm", "content");
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count(name => name == $"{Set}.webm").ShouldBe(1);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)]);
    }

    [Fact]
    public async Task PublishAsync_ALostUpload_WhoseFileDidNotArrive_IsSentAgain_FromItsStart()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count(name => name == $"{Set}.webm").ShouldBe(2);
        testiny.Blobs.Where(blob => blob.FileName == $"{Set}.webm").ShouldHaveSingleItem().Content.ShouldBe("content"u8.ToArray());

        // Three look-ups with 2 s and 4 s between them, then 2 s before the second try.
        LookUps().ShouldBe(4);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2)]);
    }

    // Only an answer of the look-up decides whether the file is sent again, so the look-up is tried again first.
    [Fact]
    public async Task PublishAsync_ALostUpload_WhoseLookUpFailsOnce_TakesTheNextAnswer()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo, afterCommit: true);
        testiny.Fail("POST", "blob/find", Refused, when: _ => LookUps() > 1, retryAfter: TimeSpan.FromSeconds(9));

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count.ShouldBe(6);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(9)]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishAsync_ALostUpload_WhoseLookUpStaysUnanswered_IsAnErrorThatSaysSo_AndIsNeverSentAgain(bool arrived)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: request => request.Query["filename"] == $"{Set}.srt", afterCommit: arrived);
        testiny.Fail("POST", "blob/find", Lost, times: int.MaxValue, when: _ => LookUps() > 1);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBe(
            $"{Set}.srt: it is not known whether the file arrived, so it was not sent again (attempt 1 of 3): Testiny POST /testcase/upload-attachment/2 answered 504 Gateway Timeout: Gateway Timeout; "
            + "looking for the files of the set failed after 3 attempts: Testiny POST /blob/find answered 504 Gateway Timeout: Gateway Timeout");
        publication.Files.ShouldBe([$"{Set}.vtt", $"{Set}.chapters.vtt"]);
        Uploads().ShouldBe([$"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.srt"]);
        LookUps().ShouldBe(4);
    }

    [Fact]
    public async Task PublishAsync_ALostUpload_WhoseLookUpIsRefused_IsAnErrorAtOnce()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);
        testiny.Fail("POST", "blob/find", HttpStatusCode.Forbidden, when: _ => LookUps() > 1);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldNotBeNull().ShouldStartWith($"{Set}.webm: it is not known whether the file arrived, so it was not sent again (attempt 1 of 3): ");
        publication.Error.ShouldContain("Testiny POST /blob/find answered 403 Forbidden");
        Uploads().Count.ShouldBe(6);
        time.Waits.ShouldBeEmpty();
    }

    // Testiny's like may take the file of twoxwords for the lost one of two_words.
    [Fact]
    public async Task PublishAsync_ALostUpload_IsNotTakenForArrived_ByAFileOfAnotherName()
    {
        StoreFiles();
        testiny.AddBlob($"{Set}-twoxwords.webm", "content");
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "two-words" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.Error.ShouldBeNull();
        Uploads().Count(name => name == $"{Set}-two_words.webm").ShouldBe(2);
        testiny.Blobs.ShouldContain(blob => blob.FileName == $"{Set}-two_words.webm");
    }

    // Those files are newer than the lost one, and there are more of them than an answer has.
    [Fact]
    public async Task PublishAsync_ALostUpload_IsFound_AmongTheNewerFilesOfManyOtherVariants()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo, afterCommit: true);
        testiny.Intercept = (request, _) =>
        {
            if (request.Path == "blob/find" && LookUps() == 2)
            {
                foreach (var letter in "abcdefghijklmnopqrstuvwxyz")
                {
                    foreach (var kind in RecordingSetFiles.All)
                    {
                        testiny.AddBlob($"{Set}-two{letter}words{kind.Suffix}", "content");
                    }
                }
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };
        var submission = Submission(new TestCaseLink("2", null));
        submission = submission with { Test = submission.Test with { Variant = "two-words" } };

        var publication = (await Publisher().PublishAsync(submission, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.Error.ShouldBeNull();
        Uploads().Count(name => name == $"{Set}-two_words.webm").ShouldBe(1);
        testiny.Blobs.Count(blob => blob.FileName.StartsWith($"{Set}-two", StringComparison.Ordinal) && !blob.FileName.StartsWith($"{Set}-two_", StringComparison.Ordinal)).ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task PublishAsync_ALostUpload_WhoseFileIsThereWithoutASize_IsNotSentAgain()
    {
        var answer = testiny.Intercept!;
        testiny.Intercept = (request, token) =>
        {
            if (IsVideo(request))
            {
                existing.Add($"{Set}.webm");
                return Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(Lost) { Content = new StringContent(string.Empty) });
            }

            return answer(request, token);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count.ShouldBe(6);
    }

    // Testiny cannot delete the part, so the whole file is a second one of its name. It is the newest, which the readers
    // of a set take, and so does the look-up when the answer of the second try is lost, too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishAsync_ALostUpload_ThatArrivedOnlyInPart_IsSentAgain_AndTheWholeFileIsRead(bool secondIsLost)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);
        if (secondIsLost)
        {
            testiny.Fail("POST", UploadPath, Lost, when: IsVideo, afterCommit: true);
        }

        testiny.Intercept = (request, _) =>
        {
            if (IsVideo(request) && Uploads().Count(name => name == $"{Set}.webm") == 1)
            {
                testiny.AddBlob($"{Set}.webm", "con");
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        testiny.Blobs.Where(blob => blob.FileName == $"{Set}.webm").Select(blob => blob.Content.Length).ShouldBe([3, 7]);
        var options = Options();
        var set = (await new TestinyRecordingSource(new TestinyClient(new HttpClient(testiny), options), options).ListAsync("2", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        set.Find(RecordingSetFiles.Video).ShouldNotBeNull().Size.ShouldBe(7);
    }

    // More than the file has: another publication of the same day and commit sent its own file of this name meanwhile.
    [Theory]
    [InlineData("con", 3)]
    [InlineData("content of another", 18)]
    public async Task PublishAsync_SaysHowMuchArrived_WhenTheWholeFileNeverDoes(string stored, int bytes)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, times: 3, when: IsVideo);
        testiny.Intercept = (request, _) =>
        {
            if (IsVideo(request))
            {
                testiny.AddBlob($"{Set}.webm", stored);
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBe($"{Set}.webm: the file arrived with {bytes} bytes instead of 7 in 3 attempts: Testiny POST /testcase/upload-attachment/2 answered 504 Gateway Timeout: Gateway Timeout");
        publication.Files.Count.ShouldBe(5);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task PublishAsync_AnUploadRefusedBeforeTheWork_IsSentAgain_WithoutALookUp(HttpStatusCode status)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, status, times: 2, when: IsVideo);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count(name => name == $"{Set}.webm").ShouldBe(3);
        LookUps().ShouldBe(1);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)]);
    }

    [Fact]
    public async Task PublishAsync_AnUploadWhoseConnectionNeverOpened_IsSentAgain_WithoutALookUp()
    {
        testiny.Intercept = (request, _) => IsVideo(request) && Uploads().Count == 6
            ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused.")
            : Task.FromResult<HttpResponseMessage?>(null);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        Uploads().Count.ShouldBe(7);
        LookUps().ShouldBe(1);
    }

    [Fact]
    public async Task PublishAsync_WaitsAtLeastTheRetryAfterOfTheAnswer()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(1));
        testiny.Fail("POST", UploadPath, HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(45));

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(45)]);
    }

    [Fact]
    public async Task PublishAsync_DoesNotWait_WhenTestinyAsksForMoreThanTheTimeOfTheRetries()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(181));

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBe($"{Set}.vtt: the file did not arrive in 1 attempt, and another one would take the retries of the case over 180 s: Testiny POST /testcase/upload-attachment/2 answered 429 Too Many Requests: Too Many Requests");
        Uploads().ShouldBe([$"{Set}.vtt"]);
        time.Waits.ShouldBeEmpty();
    }

    // An upload takes 90 s here. The second tries of the captions and of the chapters use up the 180 s, so the chapters get
    // no third one.
    [Fact]
    public async Task PublishAsync_TheRetriesOfACase_ShareTheirTime()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Refused);
        testiny.Fail("POST", UploadPath, Refused, times: 3, when: request => request.Query["filename"] == $"{Set}.chapters.vtt");
        testiny.Intercept = (request, _) =>
        {
            if (request.Path == UploadPath)
            {
                time.Advance(TimeSpan.FromSeconds(90));
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldNotBeNull().ShouldStartWith($"{Set}.chapters.vtt: the file did not arrive in 2 attempts, and another one would take the retries of the case over 180 s: ");
        Uploads().ShouldBe([$"{Set}.vtt", $"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.chapters.vtt"]);
    }

    // An upload takes 60 s here, so the files between the captions and the video take longer than the 180 s of the retries.
    [Fact]
    public async Task PublishAsync_TheUploadsThatNeedNoRetry_DoNotUseUpTheTimeOfTheRetries()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Refused);
        testiny.Fail("POST", UploadPath, Refused, when: IsVideo);
        testiny.Intercept = (request, _) =>
        {
            if (request.Path == UploadPath)
            {
                time.Advance(TimeSpan.FromSeconds(60));
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().ShouldBe([$"{Set}.vtt", $"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.srt", $"{Set}.timeline.json", $"{Set}.review.json", $"{Set}.webm", $"{Set}.webm"]);
    }

    [Fact]
    public async Task PublishAsync_AFileThatFailsThreeTimes_EndsItsSet_WithoutTheVideo()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Refused, times: 3, when: request => request.Query["filename"] == $"{Set}.srt");

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBe($"{Set}.srt: the file did not arrive in 3 attempts: Testiny POST /testcase/upload-attachment/2 answered 503 Service Unavailable: Service Unavailable");
        publication.Files.ShouldBe([$"{Set}.vtt", $"{Set}.chapters.vtt"]);
        Uploads().Count(name => name == $"{Set}.srt").ShouldBe(3);
        testiny.Blobs.Select(blob => blob.FileName).ShouldBe(publication.Files);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)]);
    }

    // The refusal of the second try says nothing about the first one, whose file came only after its own look-ups.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PublishAsync_ALostUpload_WhoseFileArrivesWhileTheNextTriesAreRefused_IsNotSentAgain(int refused)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo);
        testiny.Fail("POST", UploadPath, Refused, times: refused, when: IsVideo);
        testiny.Intercept = (request, _) =>
        {
            if (IsVideo(request) && Uploads().Count(name => name == $"{Set}.webm") == refused + 1)
            {
                testiny.AddBlob($"{Set}.webm", "content");
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count(name => name == $"{Set}.webm").ShouldBe(refused + 1);
        testiny.Blobs.Count(blob => blob.FileName == $"{Set}.webm").ShouldBe(1);
    }

    [Fact]
    public async Task PublishAsync_LooksUpTheLastAttempt_Too()
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, Refused, times: 2, when: IsVideo);
        testiny.Fail("POST", UploadPath, Lost, when: IsVideo, afterCommit: true);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBeNull();
        publication.Files.Count.ShouldBe(6);
        Uploads().Count(name => name == $"{Set}.webm").ShouldBe(3);
        testiny.Blobs.Count(blob => blob.FileName == $"{Set}.webm").ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task PublishAsync_AnotherRefusal_FailsAtOnce(HttpStatusCode status)
    {
        StoreFiles();
        testiny.Fail("POST", UploadPath, status);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldNotBeNull().ShouldStartWith($"{Set}.vtt: Testiny POST /testcase/upload-attachment/2 answered {(int)status} ");
        Uploads().Count.ShouldBe(1);
        LookUps().ShouldBe(1);
        time.Waits.ShouldBeEmpty();
    }

    [Fact]
    public async Task PublishAsync_TheLookUpOfTheSet_IsTriedAgain_AfterEveryTransientFailure()
    {
        StoreFiles();
        testiny.AddBlob($"{Set}.webm", "content");
        testiny.Fail("POST", "blob/find", Lost);
        testiny.Fail("POST", "blob/find", Refused);

        var publication = await PublishToCase2Async();

        publication.AlreadyPublished.ShouldBeTrue();
        LookUps().ShouldBe(3);
        time.Waits.ShouldBe([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)]);
    }

    // Nothing is uploaded without the look-up of the set, because its files may be there.
    [Fact]
    public async Task PublishAsync_IsAnErrorOfTheCase_WhenTheLookUpOfTheSetFailsThreeTimes()
    {
        StoreFiles();
        testiny.Fail("POST", "blob/find", Refused, times: 3);

        var publication = await PublishToCase2Async();

        publication.Error.ShouldBe("looking for the files of the set failed after 3 attempts: Testiny POST /blob/find answered 503 Service Unavailable: Service Unavailable");
        publication.Files.ShouldBeEmpty();
        Uploads().ShouldBeEmpty();
        LookUps().ShouldBe(3);
    }

    [Fact]
    public async Task PublishAsync_ACancelledCaller_StopsTheRetries()
    {
        using var cancellation = new CancellationTokenSource();
        testiny.Intercept = async (request, _) =>
        {
            if (request.Path != UploadPath)
            {
                return null;
            }

            await cancellation.CancelAsync();
            return new HttpResponseMessage(Refused) { Content = new StringContent(string.Empty) };
        };

        await Should.ThrowAsync<OperationCanceledException>(() => Publisher().PublishAsync(Submission(new TestCaseLink("2", null)), cancellation.Token));

        Uploads().Count.ShouldBe(1);
        time.Waits.ShouldBeEmpty();
    }

    // The caller stops the look-up of a lost upload: a cancellation, not a file of which nothing is known.
    [Fact]
    public async Task PublishAsync_ACancelledCaller_StopsTheLookUpOfALostUpload()
    {
        using var cancellation = new CancellationTokenSource();
        StoreFiles();
        testiny.Fail("POST", UploadPath, Lost);
        testiny.Intercept = async (request, token) =>
        {
            if (request.Path == "blob/find" && LookUps() == 2)
            {
                await cancellation.CancelAsync();
                token.ThrowIfCancellationRequested();
            }

            return null;
        };

        await Should.ThrowAsync<OperationCanceledException>(() => Publisher().PublishAsync(Submission(new TestCaseLink("2", null)), cancellation.Token));

        Uploads().Count.ShouldBe(1);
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

    private static bool IsVideo(RecordedRequest request)
    {
        return request.Query.GetValueOrDefault("filename")?.EndsWith(".webm", StringComparison.Ordinal) == true;
    }

    private static TestinyOptions Options(long maxBytes = TestinyOptions.DefaultMaxAttachmentBytes)
    {
        return new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42, MaxAttachmentBytes = maxBytes };
    }

    // The time of the waits between the tries is skipped; the time limit of a request ends only when a test advances
    // requestTime.
    private TestinyRecordingPublisher Publisher(long maxBytes = TestinyOptions.DefaultMaxAttachmentBytes)
    {
        var options = Options(maxBytes);
        return new TestinyRecordingPublisher(new TestinyClient(new HttpClient(testiny), options, requestTime), options, files, time);
    }

    // From here on the fake's own routes answer: they keep what is uploaded and list it, and Fail scripts their failures.
    private void StoreFiles()
    {
        testiny.Intercept = null;
    }

    private async Task<RecordingPublication> PublishToCase2Async()
    {
        var publications = await Publisher().PublishAsync(Submission(new TestCaseLink("2", null)), TestContext.Current.CancellationToken);
        return publications.ShouldHaveSingleItem();
    }

    // The names of the files sent so far, in their order; a file that was sent twice is there twice.
    private IReadOnlyList<string> Uploads()
    {
        return [.. testiny.To("POST", "testcase/upload-attachment/").Select(request => request.Query["filename"])];
    }

    private int LookUps()
    {
        return testiny.To("POST", "blob/find").Count;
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
