using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// Implemented by a reporter provider whose system also keeps recordings (e.g. Testiny). The runtime calls it when
// Recording:Publish is on and the configuration has a Reporting:<System> section; section is that section. Throws with a
// message that names the missing or wrong setting.
public interface ITestRecordingPublisherProvider
{
    string System { get; }

    ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section);
}
