namespace _42.Testing.UI.Automation;

// Publishes the recording of a test (its video, captions, chapters and timeline) to the cases the test links in a test
// case management system, e.g. as attachments of Testiny cases. Called once per recorded test that passed; a case
// whose recording of this commit is there already is not published again. Throws when the system refuses.
public interface ITestRecordingPublisher
{
    // The system of the case ids, as in TestCaseLink.System and Reporting:<System>.
    string System { get; }

    Task<IReadOnlyList<RecordingPublication>> PublishAsync(RecordingSubmission submission, CancellationToken cancellationToken = default);
}
