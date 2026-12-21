using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A system whose cases are files at hand, as repository mode's: SCH-TYP-06 with the alias 491.
internal sealed class LocalProvider : ITestCaseStepSourceProvider
{
    public string System => "Local";

    public bool ReadsLocalCases => true;

    public int Created { get; private set; }

    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        Created++;
        return new LocalCases();
    }
}
