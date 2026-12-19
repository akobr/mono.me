using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// The capability of a test management system to read its recordings back (e.g. Testiny's attachments of a case). The
// tools around a suite call it for the system of Reporting:CaseSystem, with its Reporting:<System> section. Throws with
// a message that names the missing or wrong setting.
public interface ITestRecordingSourceProvider : ITestManagementProvider
{
    ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section);
}
