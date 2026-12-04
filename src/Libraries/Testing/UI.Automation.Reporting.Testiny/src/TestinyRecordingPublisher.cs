using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// Publishes a recording as attachments of the Testiny cases the test links: the captions, the chapters, the SRT, the
// timeline, the terminal's cast and log, the QA review and, last, the video, named case-<id>-<yyyyMMdd>-<commit>.<kind> (the video, the captions and the SRT share
// their base name, so a desktop player loads the captions next to the downloaded video) and titled "Recording <date>
// <commit> · <kind>". Testiny keeps every set (its API key cannot delete an attachment), so the newest set is the
// reference; a set of the same day and commit that is there already (its video is) is not uploaded again. A file larger
// than MaxAttachmentBytes is left out.
public sealed class TestinyRecordingPublisher : ITestRecordingPublisher
{
    // The files of a set, in the order they are uploaded: the video last, so its presence means the set is complete.
    private static readonly (string Artifact, string Suffix, string Label)[] Files =
    [
        ("recording.vtt", ".vtt", "captions (WebVTT)"),
        ("chapters.vtt", ".chapters.vtt", "chapters (WebVTT)"),
        ("recording.srt", ".srt", "captions (SRT)"),
        ("timeline.json", ".timeline.json", "timeline"),
        ("recording.cast", ".cast", "terminal (asciicast)"),
        ("recording.log", ".log", "log"),
        ("review.json", ".review.json", "QA review"),
        ("recording.webm", ".webm", "video"),
    ];

    private readonly TestinyClient client;
    private readonly TestinyOptions options;
    private readonly IFileSystem fileSystem;

    public TestinyRecordingPublisher(TestinyClient client, TestinyOptions options, IFileSystem? fileSystem = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        this.client = client;
        this.options = options;
        this.fileSystem = fileSystem ?? new FileSystem();
    }

    public string System => TestinyTestRunReporter.SystemName;

    // The base name of a set: case-<id>-<yyyyMMdd>-<first 7 of the commit>.
    public static string BaseName(long caseId, DateTimeOffset recordedAt, string commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        return string.Create(CultureInfo.InvariantCulture, $"case-{caseId}-{recordedAt:yyyyMMdd}-{Short(commit)}");
    }

    public async Task<IReadOnlyList<RecordingPublication>> PublishAsync(RecordingSubmission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        var caseIds = submission.Test.Cases
            .Where(link => link.AppliesTo(System))
            .Select(link => TestinyCaseIds.TryParse(link.Id, out var id) ? id : (long?)null)
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var publications = new List<RecordingPublication>(caseIds.Count);
        var title = string.Create(CultureInfo.InvariantCulture, $"Recording {submission.RecordedAt:yyyy-MM-dd} {Short(submission.Commit)}");
        foreach (var caseId in caseIds)
        {
            try
            {
                publications.Add(await PublishCaseAsync(caseId, title, submission, cancellationToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                publications.Add(new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, [], AlreadyPublished: false, Error: exception.Message));
            }
        }

        return publications;
    }

    private static string Short(string commit)
    {
        var trimmed = commit.Trim();
        return trimmed.Length > 7 ? trimmed[..7] : trimmed;
    }

    // One case's set: nothing when its video is there, else the files of the set it lacks, the video last.
    private async Task<RecordingPublication> PublishCaseAsync(long caseId, string title, RecordingSubmission submission, CancellationToken cancellationToken)
    {
        var baseName = BaseName(caseId, submission.RecordedAt, submission.Commit);
        var existing = await client.FindBlobsAsync(options.ProjectId, $"{baseName}.%", cancellationToken: cancellationToken);
        if (existing.Any(blob => string.Equals(blob.FileName, $"{baseName}.webm", StringComparison.Ordinal)))
        {
            return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, [.. existing.Select(blob => blob.FileName ?? string.Empty)], AlreadyPublished: true);
        }

        // A set without its video (e.g. one larger than the limit) is completed, not uploaded again: the files of the set
        // there already are skipped.
        var present = existing.Select(blob => blob.FileName).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var uploaded = new List<string>();
        foreach (var (artifactName, suffix, label) in Files)
        {
            if (submission.Files.FirstOrDefault(file => string.Equals(file.Name, artifactName, StringComparison.Ordinal)) is not { } artifact
                || !fileSystem.File.Exists(artifact.Path)
                || fileSystem.FileInfo.New(artifact.Path).Length > options.MaxAttachmentBytes)
            {
                continue;
            }

            var fileName = baseName + suffix;
            if (present.Contains(fileName))
            {
                uploaded.Add(fileName);
                continue;
            }

            try
            {
                await using var content = fileSystem.File.OpenRead(artifact.Path);
                await client.UploadCaseAttachmentAsync(caseId, content, $"{title} · {label}", fileName, artifact.MimeType, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, uploaded, AlreadyPublished: false, Error: $"{fileName}: {exception.Message}");
            }

            uploaded.Add(fileName);
        }

        return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, uploaded, AlreadyPublished: false);
    }
}
