using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// The capability of a test management system to keep recordings (e.g. Testiny, as attachments of its cases). The
// runtime calls it when Recording:Publish is on and the configuration has a Reporting:<System> section; section is that
// section. Throws with a message that names the missing or wrong setting.
public interface ITestRecordingPublisherProvider : ITestManagementProvider
{
    ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section);
}
