namespace _42.Testing.UI.Automation;

// The provider of a test management system, where the cases that tests link ([TestCase]) are kept, e.g. Testiny. It
// implements the capability contracts its system has: ITestRunReporterProvider (report a run),
// ITestCaseStepSourceProvider (read a case), ITestRecordingPublisherProvider (publish a recording) and
// ITestRecordingSourceProvider (read recordings back). The consuming project registers it once
// (IUiAutomationSetup.TestManagementProviders), and the runtime picks each capability by its contract. Whatever the
// provider offers, its settings are the section Reporting:<System>.
public interface ITestManagementProvider
{
    // The system's name, e.g. "Testiny": Reporting:<System>, the names in Reporting:Systems and Reporting:CaseSystem,
    // and TestCaseAttribute.System.
    string System { get; }

    // The id in the system's canonical form, e.g. "12" for Testiny's "TC-12"; null when the id is not one of the
    // system's. By default the trimmed id, and null for an empty one.
    string? NormalizeCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
