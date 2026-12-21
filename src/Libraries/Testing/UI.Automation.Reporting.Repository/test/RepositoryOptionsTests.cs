using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryOptionsTests
{
    [Fact]
    public void BindOptions_ReadsTheSection_WithItsDefaults()
    {
        var options = RepositoryProvider.BindOptions(Section(("CaseUrlTemplate", "https://example.com/{Path}")));

        options.CasesPath.ShouldBe("cases");
        options.Runs.ShouldBeFalse();
        options.CaseUrlTemplate.ShouldBe("https://example.com/{Path}");
    }

    [Fact]
    public void BindOptions_RefusesAnEmptyCasesPath_NamingTheKey()
    {
        Should.Throw<InvalidOperationException>(() => RepositoryProvider.BindOptions(Section(("CasesPath", " "))))
            .Message.ShouldStartWith("CasesPath must not be empty; it is the folder of the case files (Reporting:Repository:CasesPath");
    }

    [Theory]
    [InlineData("{Path2}")]
    [InlineData("{Case-Id}")]
    [InlineData("{}")]
    public void Validate_RefusesAnythingElseInBraces(string placeholder)
    {
        new RepositoryOptions { CaseUrlTemplate = $"https://example.com/{placeholder}/{{Path}}" }.Validate()
            .ShouldBe([$"CaseUrlTemplate has the unknown placeholder {placeholder}; use {{CaseId}}, {{Path}}."]);
    }

    [Fact]
    public void FormatCaseUrl_EscapesTheIdAndEachNameOfThePath()
    {
        var testCase = RepositoryCaseParser.Parse(CaseFiles.Case("SCH-TYP-06", "SchemaRestoreTests.Schema_Restore"), "Schemas/Restore Tests/SCH-TYP-06.md").Case!;

        new RepositoryOptions { CaseUrlTemplate = "https://example.com/{Path}?case={caseid}" }.FormatCaseUrl(testCase)
            .ShouldBe(new Uri("https://example.com/Schemas/Restore%20Tests/SCH-TYP-06.md?case=SCH-TYP-06"));
        new RepositoryOptions().FormatCaseUrl(testCase).ShouldBeNull();
        new RepositoryOptions { CaseUrlTemplate = "cases/{Path}" }.FormatCaseUrl(testCase).ShouldBeNull();
    }

    private static IConfigurationSection Section(params (string Key, string Value)[] values)
    {
        var data = values.ToDictionary(value => $"Reporting:Repository:{value.Key}", value => (string?)value.Value);
        return new ConfigurationBuilder().AddInMemoryCollection(data).Build().GetSection("Reporting:Repository");
    }
}
