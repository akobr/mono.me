using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Abstractions.UnitTests;

public sealed class TestManagementProviderTests
{
    [Theory]
    [InlineData("SCH-TYP-06", "SCH-TYP-06")]
    [InlineData("  491 ", "491")]
    [InlineData("TC-12", "TC-12")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void NormalizeCaseId_ByDefault_IsTheTrimmedId(string id, string? expected)
    {
        ITestManagementProvider provider = new StepsOnly();

        provider.NormalizeCaseId(id).ShouldBe(expected);
    }

    // A provider that reads cases only, without its own NormalizeCaseId.
    private sealed class StepsOnly : ITestCaseStepSourceProvider
    {
        public string System => "Steps";

        public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
        {
            throw new NotSupportedException();
        }
    }
}
