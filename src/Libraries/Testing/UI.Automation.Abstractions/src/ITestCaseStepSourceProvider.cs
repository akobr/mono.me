using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// The capability of a test management system to read its cases: their titles, links and steps (e.g. Testiny). The
// runtime calls it in recording mode, whether or not the run is reported, when the configuration has a
// Reporting:<System> section; section is that section. The tools around a suite call it for the system of
// Reporting:CaseSystem. Throws with a message that names the missing or wrong setting.
public interface ITestCaseStepSourceProvider : ITestManagementProvider
{
    // Whether the step source reads its cases from files at hand, without a service or a secret (an
    // ILocalTestCaseStepSource), e.g. repository mode: the tools around a suite then read the cases through it, in place
    // of a snapshot, and resolve an alias to its case's id. False by default.
    bool ReadsLocalCases => false;

    ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section);
}
