using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// Implemented by a reporter provider whose system also holds the steps of its cases (e.g. Testiny). The runtime calls it
// in recording mode, whether or not the run is reported, when the configuration has a Reporting:<System> section;
// section is that section. Throws with a message that names the missing or wrong setting.
public interface ITestCaseStepSourceProvider
{
    string System { get; }

    ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section);
}
