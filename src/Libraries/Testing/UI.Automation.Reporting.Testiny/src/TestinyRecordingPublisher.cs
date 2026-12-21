using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// Publishes a recording as attachments of the Testiny cases the test links: the files of RecordingSetFiles in its order
// (the captions, the chapters, the SRT, the timeline, the terminal's cast and log, the QA review and, last, the video),
// named <base name><suffix> by RecordingSetName, case-<id>-<yyyyMMdd>-<commit7>, and -<variant> for a test that runs a
// variant of JSON models, so variants that link one case have a set each (the video, the captions and the SRT share
// their base name, so a desktop player loads the captions next to the downloaded video), and titled "Recording <date>
// <commit> · <label>", or "Recording <date> <commit> (<variant>) · <label>". Testiny keeps every set (its API key cannot
// delete an attachment), so the newest set is the reference (TestinyRecordingSource reads them back); a set of the same
// day, commit and variant that is there already (its video is) is not uploaded again. A file larger than
// MaxAttachmentBytes is left out. A commit or a variant that cannot name a set (the first 7 characters of the commit are
// not letters, digits or '_') is an error of each case's publication.
public sealed class TestinyRecordingPublisher : ITestRecordingPublisher
{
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

    // The base name of a set: case-<id>-<yyyyMMdd>-<first 7 of the commit>, and -<variant> ('-' written '_') for a test
    // that is a variant (TestIdentity.Variant), as RecordingSetName.Create makes it; throws ArgumentException for a
    // commit or a variant that cannot name a set.
    public static string BaseName(long caseId, DateTimeOffset recordedAt, string commit, string? variant = null)
    {
        ArgumentNullException.ThrowIfNull(commit);
        return RecordingSetName.Create(caseId.ToString(CultureInfo.InvariantCulture), recordedAt, commit, variant);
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
        var variant = submission.Test.Variant is { } name ? $" ({name})" : string.Empty;
        var title = string.Create(CultureInfo.InvariantCulture, $"Recording {submission.RecordedAt:yyyy-MM-dd} {RecordingSetName.ShortCommit(submission.Commit)}{variant}");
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

    // One case's set: nothing when its video is there, else the files of the set it lacks, the video last.
    private async Task<RecordingPublication> PublishCaseAsync(long caseId, string title, RecordingSubmission submission, CancellationToken cancellationToken)
    {
        var baseName = BaseName(caseId, submission.RecordedAt, submission.Commit, submission.Test.Variant);

        // The search is a like, where '_' (of a variant's name) may stand for any character: only the files whose name
        // starts with exactly "<base name>." are of this set.
        var existing = (await client.FindBlobsAsync(options.ProjectId, $"{baseName}.%", cancellationToken: cancellationToken))
            .Where(blob => blob.FileName?.StartsWith($"{baseName}.", StringComparison.Ordinal) == true)
            .ToList();
        if (existing.Any(blob => string.Equals(blob.FileName, baseName + RecordingSetFiles.Video.Suffix, StringComparison.Ordinal)))
        {
            return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, [.. existing.Select(blob => blob.FileName ?? string.Empty)], AlreadyPublished: true);
        }

        // A set without its video (e.g. one larger than the limit) is completed, not uploaded again: the files of the set
        // there already are skipped.
        var present = existing.Select(blob => blob.FileName).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var uploaded = new List<string>();
        foreach (var kind in RecordingSetFiles.All)
        {
            if (submission.Files.FirstOrDefault(file => string.Equals(file.Name, kind.Artifact, StringComparison.Ordinal)) is not { } artifact
                || !fileSystem.File.Exists(artifact.Path)
                || fileSystem.FileInfo.New(artifact.Path).Length > options.MaxAttachmentBytes)
            {
                continue;
            }

            var fileName = baseName + kind.Suffix;
            if (present.Contains(fileName))
            {
                uploaded.Add(fileName);
                continue;
            }

            try
            {
                await using var content = fileSystem.File.OpenRead(artifact.Path);
                await client.UploadCaseAttachmentAsync(caseId, content, $"{title} · {kind.Label}", fileName, artifact.MimeType, cancellationToken);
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
