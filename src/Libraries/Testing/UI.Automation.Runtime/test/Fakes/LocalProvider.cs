using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A system whose cases are files at hand, as repository mode's: SCH-TYP-06 with the alias 491. Refuse makes
// CreateStepSource throw with its message, FindFails every FindCaseId of its cases.
internal sealed class LocalProvider(string system = "Local") : ITestCaseStepSourceProvider
{
    public string System { get; } = system;

    public bool ReadsLocalCases => true;

    public int Created { get; private set; }

    public string? Refuse { get; init; }

    public Exception? FindFails { get; init; }

    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        Created++;
        if (Refuse is { } message)
        {
            throw new InvalidOperationException(message);
        }

        return new LocalCases(System) { FindFails = FindFails };
    }
}
