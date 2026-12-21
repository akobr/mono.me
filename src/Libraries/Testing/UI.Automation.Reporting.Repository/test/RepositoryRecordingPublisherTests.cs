using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryRecordingPublisherTests
{
    private const string Set = "SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db";

    private static readonly string Artifacts = MockUnixSupport.Path(@"C:\suite\bin\TestResults\artifacts\run\SchemaRestoreTests");

    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.FromHours(1));

    // The files of a recorded test, in another order than a set's.
    private static readonly (string Name, string Mime, ArtifactKind Kind, string Text)[] ArtifactFiles =
    [
        ("recording.webm", "video/webm", ArtifactKind.Video, "the video"),
        ("timeline.json", "application/json", ArtifactKind.Timeline, "{}"),
        ("recording.vtt", "text/vtt", ArtifactKind.Subtitles, "WEBVTT"),
        ("chapters.vtt", "text/vtt", ArtifactKind.Subtitles, "WEBVTT"),
        ("recording.srt", "application/x-subrip", ArtifactKind.Subtitles, "1"),
        ("output.json", "application/json", ArtifactKind.OutputModel, "{}"),
        ("review.json", "application/json", ArtifactKind.Review, "{}"),
        ("input.json", "application/json", ArtifactKind.InputModel, "{}"),
    ];

    private readonly MockFileSystem files = CaseFiles.Folder((CaseFiles.ExamplePath, CaseFiles.Example));

    private readonly MemoryRecordingStore store = new();

    public RepositoryRecordingPublisherTests()
    {
        foreach (var file in ArtifactFiles)
        {
            files.AddFile(files.Path.Combine(Artifacts, file.Name), new MockFileData(file.Text));
        }
    }

    [Fact]
    public async Task Publish_PutsTheSetInOrder_TheVideoLast_IntoTheFolderOfTheCase()
    {
        var publisher = Create();

        var publications = await publisher.PublishAsync(Submission(new TestCaseLink("491", null)), TestContext.Current.CancellationToken);

        var publication = publications.ShouldHaveSingleItem();
        publication.System.ShouldBe("Repository");
        publication.CaseId.ShouldBe("SCH-TYP-06");
        publication.Title.ShouldBe("Recording 2026-12-19 3a6b6db");
        publication.AlreadyPublished.ShouldBeFalse();
        publication.Error.ShouldBeNull();
        string[] expected = [$"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.srt", $"{Set}.timeline.json", $"{Set}.input.json", $"{Set}.output.json", $"{Set}.review.json", $"{Set}.webm"];
        store.Puts.ShouldBe(expected);
        publication.Files.ShouldBe(expected);
        store.Text($"{Set}.webm").ShouldBe("the video");
        store.ContentType($"{Set}.webm").ShouldBe("video/webm");
    }

    [Fact]
    public async Task Publish_OfASetThatIsThere_WritesNothing()
    {
        var publisher = Create();
        await publisher.PublishAsync(Submission(new TestCaseLink("SCH-TYP-06", null)), TestContext.Current.CancellationToken);

        var again = (await publisher.PublishAsync(Submission(new TestCaseLink("491", null)), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        again.AlreadyPublished.ShouldBeTrue();
        store.Puts.Count.ShouldBe(8);
    }

    [Fact]
    public async Task Publish_OfTwoVariantsThatLinkOneCase_WritesASetOfEach()
    {
        var publisher = Create();

        var type = (await publisher.PublishAsync(Submission("type", new TestCaseLink("491", null)), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        var twoWords = (await publisher.PublishAsync(Submission("two-words", new TestCaseLink("SCH-TYP-06", null)), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        type.Title.ShouldBe("Recording 2026-12-19 3a6b6db (type)");
        type.AlreadyPublished.ShouldBeFalse();
        type.Files.ShouldBe([$"{Set}-type.vtt", $"{Set}-type.chapters.vtt", $"{Set}-type.srt", $"{Set}-type.timeline.json", $"{Set}-type.input.json", $"{Set}-type.output.json", $"{Set}-type.review.json", $"{Set}-type.webm"]);
        twoWords.Title.ShouldBe("Recording 2026-12-19 3a6b6db (two-words)");
        twoWords.AlreadyPublished.ShouldBeFalse();
        twoWords.Files[^1].ShouldBe($"{Set}-two_words.webm");
        store.Puts.Count.ShouldBe(16);

        var sets = await RecordingStoreSets.ListAsync(store, "Repository", "SCH-TYP-06", "SCH-TYP-06", TestContext.Current.CancellationToken);
        sets.Select(set => set.Variant).Order(StringComparer.Ordinal).ShouldBe(["two-words", "type"]);
        sets.ShouldAllBe(set => set.Complete);
    }

    [Fact]
    public async Task Publish_LeavesOutTheLinksOfOtherSystems_AndOfNoCase_AndPublishesACaseOnce()
    {
        var publisher = Create();

        var publications = await publisher.PublishAsync(
            Submission(new TestCaseLink("491", "Testiny"), new TestCaseLink("SCH-TYP-07", null), new TestCaseLink("SCH-TYP-06", "Repository"), new TestCaseLink("491", null)),
            TestContext.Current.CancellationToken);

        publications.ShouldHaveSingleItem().CaseId.ShouldBe("SCH-TYP-06");
    }

    [Fact]
    public async Task Publish_LeavesOutAMissingFile_AndReportsAFailureOfTheStore()
    {
        files.File.Delete(files.Path.Combine(Artifacts, "review.json"));
        store.FailOn = $"{Set}.timeline.json";
        var publisher = Create();

        var publication = (await publisher.PublishAsync(Submission(new TestCaseLink("491", null)), TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.Error.ShouldBe("case-SCH-TYP-06-20261219-3a6b6db.timeline.json: The store is full.");
        publication.Files.ShouldBe([$"{Set}.vtt", $"{Set}.chapters.vtt", $"{Set}.srt"]);
        store.Puts.ShouldNotContain($"{Set}.webm");
    }

    [Fact]
    public async Task Publish_OfACommitThatCannotNameASet_IsAnErrorOfTheCase()
    {
        var publisher = Create();

        var publication = (await publisher.PublishAsync(Submission(new TestCaseLink("491", null)) with { Commit = "not/a.commit" }, TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        publication.Error.ShouldNotBeNull().ShouldContain("cannot name a recording set");
        store.Puts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Provider_PublishesIntoTheStoreOfTheServices()
    {
        var services = new FakeServices().With<System.IO.Abstractions.IFileSystem>(files).With<IRecordingStore>(store);
        var section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Reporting:Repository:CasesPath"] = "cases" }).Build().GetSection("Reporting:Repository");

        var publisher = new RepositoryProvider(CaseFiles.BaseDirectory).CreateRecordingPublisher(services, section);
        await publisher.PublishAsync(Submission(new TestCaseLink("491", null)), TestContext.Current.CancellationToken);

        store.Puts.Last().ShouldBe($"{Set}.webm");
    }

    private RepositoryRecordingPublisher Create()
    {
        return new RepositoryRecordingPublisher(store, () => RepositoryCases.Load(CaseFiles.Root, files), files);
    }

    private RecordingSubmission Submission(params TestCaseLink[] links)
    {
        return Submission(null, links);
    }

    // variant: the $name of the test's variant; null for a test without JSON models.
    private RecordingSubmission Submission(string? variant, params TestCaseLink[] links)
    {
        var artifacts = ArtifactFiles
            .Select(file => new TestArtifact(file.Name, files.Path.Combine(Artifacts, file.Name), file.Mime, file.Kind, file.Text.Length))
            .ToArray();
        var displayName = $"Schema_Restore({variant ?? "type"})";
        var test = new TestIdentity($"Suite/SchemaRestoreTests/Schema_Restore/{displayName}", displayName, "Suite.Tests.Schemas.SchemaRestoreTests", "Schema_Restore", "Suite", [], links) { Variant = variant };
        return new RecordingSubmission(test, "3a6b6db0123456789", RecordedAt, artifacts);
    }
}
