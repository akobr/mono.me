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
//
// A file that fails transiently is sent up to MaxAttempts times, but never blindly: when Testiny may have stored it although
// the answer was lost (TestinyTransientException.MayHaveBeenApplied, of this try or an earlier one), the file is looked up
// by its name first. It is sent again only when Testiny answers that it is not there, and it is an error that says so when
// Testiny does not answer that either. Any other refusal fails at once. A file that finally fails ends its set, because the
// video, the last file, marks a set as complete; publishing the set again adds what it lacks.
//
// The scope publishes without a cancellation, so the retries are bounded here: by MaxAttempts, and by MaxRetryTime for all
// files of a case together. A Testiny that answers nothing costs a case MaxAttempts look-ups of RequestTimeoutSeconds each.
public sealed class TestinyRecordingPublisher : ITestRecordingPublisher
{
    // Tries of one upload, and requests of one look-up.
    private const int MaxAttempts = 3;

    // Files per look-up of a set: many more than a set has, so the files of another variant that the like takes for this
    // one's (twoxwords for two_words) do not push the set's own files out of the answer.
    private const int MaxFoundFiles = 100;

    // The wait before the second try; it doubles with each further one.
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(2);

    // The time that the retries of one case have together, for each file from its first wait until it is uploaded: room for
    // three tries of the largest file (100 s each by default). A longer Retry-After, such as one of a maintenance, is not
    // waited for, because every test of the run would wait for it.
    private static readonly TimeSpan MaxRetryTime = TimeSpan.FromMinutes(3);

    private readonly TestinyClient client;
    private readonly TestinyOptions options;
    private readonly IFileSystem fileSystem;
    private readonly TimeProvider timeProvider;

    // The waits between the tries go through timeProvider (TimeProvider.System when null).
    public TestinyRecordingPublisher(TestinyClient client, TestinyOptions options, IFileSystem? fileSystem = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        this.client = client;
        this.options = options;
        this.fileSystem = fileSystem ?? new FileSystem();
        this.timeProvider = timeProvider ?? TimeProvider.System;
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

    private static string Attempts(int count)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "attempt" : "attempts")}");
    }

    // Whether Testiny holds the whole file, as far as it tells: a blob without a size counts. A file that arrived only in
    // part cannot be deleted, so the whole one is sent again: it is the newest of its name then, which the readers take.
    // Only a file that this publication sent is compared: one that was there before may be of another recording of the
    // same commit, whose size differs.
    private static bool IsComplete(TestinyBlob blob, long length)
    {
        return blob.Size is not { } size || (long)Math.Round(size) == length;
    }

    // One case's set: nothing when its video is there, else the files of the set it lacks, the video last.
    private async Task<RecordingPublication> PublishCaseAsync(long caseId, string title, RecordingSubmission submission, CancellationToken cancellationToken)
    {
        var baseName = BaseName(caseId, submission.RecordedAt, submission.Commit, submission.Test.Variant);
        var retries = new RetryTime(timeProvider);

        // The search is a like, where '_' (of a variant's name) may stand for any character: only the files whose name starts
        // with exactly "<base name>." are of this set.
        var existing = (await FindFilesAsync($"{baseName}.%", isExpected: null, retries, cancellationToken))
            .Where(blob => blob.FileName?.StartsWith($"{baseName}.", StringComparison.Ordinal) == true)
            .ToList();
        retries.Stop();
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
                await UploadAsync(caseId, artifact, $"{title} · {kind.Label}", fileName, retries, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, uploaded, AlreadyPublished: false, Error: $"{fileName}: {exception.Message}");
            }

            retries.Stop();
            uploaded.Add(fileName);
        }

        return new RecordingPublication(System, caseId.ToString(CultureInfo.InvariantCulture), title, uploaded, AlreadyPublished: false);
    }

    // Sends one file until Testiny has it, up to MaxAttempts times; throws with what is known of the file when it does not.
    private async Task UploadAsync(long caseId, TestArtifact artifact, string title, string fileName, RetryTime retries, CancellationToken cancellationToken)
    {
        var length = fileSystem.FileInfo.New(artifact.Path).Length;
        double? storedPart = null;
        var mayHaveArrived = false;
        for (var attempt = 1; ; attempt++)
        {
            TestinyTransientException failure;
            try
            {
                // Each try opens the file again: the client disposes the content.
                await using var content = fileSystem.File.OpenRead(artifact.Path);
                await client.UploadCaseAttachmentAsync(caseId, content, title, fileName, artifact.MimeType, cancellationToken);
                return;
            }
            catch (TestinyTransientException exception)
            {
                failure = exception;
            }

            // Also after an earlier try: its file may have come since, whatever became of this one.
            mayHaveArrived |= failure.MayHaveBeenApplied;
            if (mayHaveArrived)
            {
                TestinyBlob? stored;
                try
                {
                    stored = await FindUploadedAsync(fileName, length, retries, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException($"it is not known whether the file arrived, so it was not sent again (attempt {attempt} of {MaxAttempts}): {failure.Message.TrimEnd('.')}; {exception.Message}", exception);
                }

                if (stored is not null && IsComplete(stored, length))
                {
                    return;
                }

                storedPart = stored?.Size;
            }

            if (attempt == MaxAttempts || !await retries.WaitAsync(attempt, failure.RetryAfter, cancellationToken))
            {
                var arrived = storedPart is { } bytes ? string.Create(CultureInfo.InvariantCulture, $"the file arrived with {bytes:0} bytes instead of {length}") : "the file did not arrive";
                var limit = attempt == MaxAttempts ? string.Empty : string.Create(CultureInfo.InvariantCulture, $", and another one would take the retries of the case over {MaxRetryTime.TotalSeconds:0} s");
                throw new InvalidOperationException($"{arrived} in {Attempts(attempt)}{limit}: {failure.Message}", failure);
            }
        }
    }

    // The file of this name that Testiny holds, or null. Of several the newest, because the readers of a set take the newest
    // (TestinyRecordingSource and the recording player). It is asked for by its whole name, so no other file of the case, such
    // as those that other variants upload meanwhile, can push it out of the answer.
    private async Task<TestinyBlob?> FindUploadedAsync(string fileName, long length, RetryTime retries, CancellationToken cancellationToken)
    {
        var files = await FindFilesAsync(fileName, files => Newest(files) is { } file && IsComplete(file, length), retries, cancellationToken);
        return Newest(files);

        TestinyBlob? Newest(IReadOnlyList<TestinyBlob> found)
        {
            return found.FirstOrDefault(blob => string.Equals(blob.FileName, fileName, StringComparison.Ordinal));
        }
    }

    // The files whose names match the pattern of a like, newest first, in at most MaxAttempts requests. A look-up only
    // reads, so it is tried again after a transient failure, and also while its answer is not the expected one: a file whose
    // answer was lost may still be on its way. Returns the last answer; throws when the last request failed.
    private async Task<IReadOnlyList<TestinyBlob>> FindFilesAsync(string fileNamePattern, Func<IReadOnlyList<TestinyBlob>, bool>? isExpected, RetryTime retries, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var files = await client.FindBlobsAsync(options.ProjectId, fileNamePattern, MaxFoundFiles, cancellationToken);
                if (isExpected is null || isExpected(files) || attempt == MaxAttempts || !await retries.WaitAsync(attempt, retryAfter: null, cancellationToken))
                {
                    return files;
                }
            }
            catch (TestinyTransientException exception)
            {
                if (attempt == MaxAttempts || !await retries.WaitAsync(attempt, exception.RetryAfter, cancellationToken))
                {
                    throw new InvalidOperationException($"looking for the files of the set failed after {Attempts(attempt)}: {exception.Message}", exception);
                }
            }
        }
    }

    // The waits of one case's retries, which share MaxRetryTime.
    private sealed class RetryTime(TimeProvider timeProvider)
    {
        private TimeSpan spent;
        private long? started;

        // Waits after the given try: FirstWait, doubled with each further try, and at least retryAfter. False, without a
        // wait, when that would end after MaxRetryTime, so there is no further try.
        public async Task<bool> WaitAsync(int attempt, TimeSpan? retryAfter, CancellationToken cancellationToken)
        {
            started ??= timeProvider.GetTimestamp();

            var wait = FirstWait * Math.Pow(2, attempt - 1);
            if (retryAfter > wait)
            {
                wait = retryAfter.Value;
            }

            if (spent + timeProvider.GetElapsedTime(started.Value) + wait > MaxRetryTime)
            {
                return false;
            }

            await Task.Delay(wait, timeProvider, cancellationToken);
            return true;
        }

        // What was retried is done. The time until the next wait is of requests that need no retry, however slow they are, so
        // it does not count: an early hiccup must not take the retries of the video, the last file.
        public void Stop()
        {
            if (started is { } since)
            {
                spent += timeProvider.GetElapsedTime(since);
                started = null;
            }
        }
    }
}
