using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A system whose ids are the digits of TC-<digits>, as Testiny's.
internal sealed class DigitsProvider : ITestCaseStepSourceProvider
{
    public string System => "Digits";

    public string? NormalizeCaseId(string id)
    {
        var trimmed = id.Trim();
        var digits = trimmed.StartsWith("TC-", StringComparison.Ordinal) ? trimmed[3..] : trimmed;
        return digits.Length > 0 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        throw new NotSupportedException();
    }
}
