namespace _42.Testing.UI.Automation;

// Lists and reads the recording sets of a case, newest first, e.g. for the freshness check of recordings: the sets a
// publisher of the same system published (Testiny's attachments of the case, a recording store's folder of the case).
// Throws when the system cannot be read.
public interface ITestRecordingSource
{
    // The system of the case ids, as in TestCaseLink.System and Reporting:<System>.
    string System { get; }

    // The sets of the case, newest first; a set without its video is listed too, as not Complete. Empty for a case
    // without recordings.
    Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default);

    // The content of a file of a listed set; the caller disposes it.
    Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default);
}
