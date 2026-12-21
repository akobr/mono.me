using System.Globalization;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// Reads back the recording sets that TestinyRecordingPublisher put on the cases of one Testiny project
// (Reporting:Testiny:ProjectId). A case's attachments cannot be listed by the case, so its sets are found by their names:
// POST /blob/find of case-<id>-% (newest first, at most limit blobs), grouped into sets by RecordingSet.Group: a set per
// case-<id>-<yyyyMMdd>-<commit7>[-<variant>], so the variants of a test that link the case have a set each. A file is
// read with GET /blob/raw/{id}/{blobId}; its Locator is "<id>/<blob id>". The case id is taken as TestinyCaseIds takes
// it ("TC-12" is case 12), and an id that is not Testiny's has no sets. A blob without its ids cannot be read, so it is
// left out. Errors of the API are thrown (TestinyApiException, TestinyTransientException).
public sealed class TestinyRecordingSource : ITestRecordingSource
{
    // Blobs per listing, one page: the page size that the recording player's helper asks Testiny for, about 60 sets of 8
    // files. The sets of every variant of the case share it.
    public const int DefaultLimit = 500;

    private readonly TestinyClient client;
    private readonly TestinyOptions options;
    private readonly int limit;

    public TestinyRecordingSource(TestinyClient client, TestinyOptions options, int limit = DefaultLimit)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ProjectId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        this.client = client;
        this.options = options;
        this.limit = limit;
    }

    public string System => TestinyTestRunReporter.SystemName;

    // The locator of a blob's file: its id and its blob id, as GET /blob/raw/{id}/{blobId} takes them.
    public static string Locator(long id, string blobId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobId);
        return string.Create(CultureInfo.InvariantCulture, $"{id}/{blobId}");
    }

    public async Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caseId);

        if (!TestinyCaseIds.TryParse(caseId, out var id))
        {
            return [];
        }

        var canonical = id.ToString(CultureInfo.InvariantCulture);
        var blobs = await client.FindBlobsAsync(options.ProjectId, $"{RecordingSetName.CasePrefix(canonical)}%", limit, cancellationToken);
        var files = blobs
            .Where(blob => blob.Id is not null && !string.IsNullOrWhiteSpace(blob.BlobId) && !string.IsNullOrEmpty(blob.FileName))
            .Select(blob => RecordingSetFile.FromName(blob.FileName!, Size(blob.Size), Locator(blob.Id!.Value, blob.BlobId!)))
            .OfType<RecordingSetFile>();
        return RecordingSet.Group(System, canonical, files);
    }

    public async Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (!TryParseLocator(file.Locator, out var id, out var blobId))
        {
            throw new ArgumentException($"{file.Name} is no file of a Testiny recording set: its locator '{file.Locator}' is not <id>/<blob id>.", nameof(file));
        }

        var content = await client.DownloadBlobAsync(id, blobId, file.Size, cancellationToken);
        return new MemoryStream(content, writable: false);
    }

    // The id before the first '/', the blob id after it.
    private static bool TryParseLocator(string? locator, out long id, out string blobId)
    {
        id = 0;
        blobId = string.Empty;

        var separator = locator?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        if (separator <= 0
            || separator == locator!.Length - 1
            || !long.TryParse(locator.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out id))
        {
            return false;
        }

        blobId = locator[(separator + 1)..];
        return !string.IsNullOrWhiteSpace(blobId);
    }

    // Testiny's size is a number; 0 when it is not given.
    private static long Size(double? size)
    {
        return size is { } value && value > 0 ? (long)Math.Round(value) : 0;
    }
}
