using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Reporting;

// One list of providers: the runtime picks each capability by its contract, so a system need not report runs to read
// cases or keep recordings.
public sealed class TestManagementProvidersTests
{
    private readonly ListLogger logger = new();
    private readonly FakeReporterProvider testiny = new("Testiny");
    private readonly FakeCaseProvider repository = new("Repository");

    [Fact]
    public void TestCaseStepCatalog_TakesAStepSourceThatReportsNoRuns()
    {
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Testiny:ApiKey"] = "key", ["Reporting:Repository:CasesPath"] = "cases" });

        var catalog = TestCaseStepCatalog.Create(settings, [testiny, repository], EmptyServiceProvider.Instance, logger);

        catalog.ShouldNotBeNull().Sources.ShouldHaveSingleItem().ShouldBeSameAs(repository.Steps);
        repository.Section.ShouldNotBeNull()["CasesPath"].ShouldBe("cases");
        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void RecordingPublisherFactory_TakesAPublisherThatReportsNoRuns()
    {
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Repository:CasesPath"] = "cases" });

        var publishers = RecordingPublisherFactory.Create(settings, [testiny, repository], EmptyServiceProvider.Instance, logger);

        publishers.ShouldHaveSingleItem().ShouldBeSameAs(repository.Publisher);
    }

    [Fact]
    public async Task ReporterSelection_LeavesOutAProviderThatReportsNoRuns()
    {
        var settings = Settings(new Dictionary<string, string?>
        {
            ["Reporting:Enabled"] = "true",
            ["Reporting:Testiny:ApiKey"] = "key",
            ["Reporting:Repository:CasesPath"] = "cases",
        });

        var reporters = await ReporterSelection.CreateAsync(settings, [repository, testiny], EmptyServiceProvider.Instance, TestData.Run(), logger);

        reporters.ShouldHaveSingleItem().System.ShouldBe("Testiny");
        repository.Section.ShouldBeNull();
    }

    [Fact]
    public async Task ReporterSelection_SelectsNothing_WhenOnlyAProviderThatReportsNoRunsIsConfigured()
    {
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Enabled"] = "true", ["Reporting:Repository:CasesPath"] = "cases" });

        var selectNone = await Should.ThrowAsync<UiAutomationSettingsException>(() => ReporterSelection.CreateAsync(settings, [repository, testiny], EmptyServiceProvider.Instance, TestData.Run(), logger));
        var noReporter = await Should.ThrowAsync<UiAutomationSettingsException>(() => ReporterSelection.CreateAsync(settings, [repository], EmptyServiceProvider.Instance, TestData.Run(), logger));

        selectNone.Message.ShouldBe("Reporting:Enabled is true, but no reporter is selected; set Reporting:Systems or add a Reporting:<System> section for one of: Testiny.");
        noReporter.Message.ShouldBe("Reporting:Enabled is true, but the setup registers no reporter provider.");
    }

    [Fact]
    public async Task ReporterSelection_RefusesASystemOfReportingSystems_WhoseProviderReportsNoRuns()
    {
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Enabled"] = "true", ["Reporting:Systems:0"] = "Repository" });

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => ReporterSelection.CreateAsync(settings, [repository, testiny], EmptyServiceProvider.Instance, TestData.Run(), logger));

        exception.Message.ShouldBe("Reporting:Systems names 'Repository', whose provider does not report runs; reporters: Testiny.");
    }

    [Fact]
    public void NormalizeCaseId_OfAProviderWithoutItsOwn_IsTheTrimmedId()
    {
        ITestManagementProvider provider = repository;

        provider.NormalizeCaseId(" SCH-TYP-06 ").ShouldBe("SCH-TYP-06");
        provider.NormalizeCaseId("  ").ShouldBeNull();
    }

    private static UiAutomationSettings Settings(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new UiAutomationSettings(configuration, AppContext.BaseDirectory)
        {
            Reporting = configuration.GetSection("Reporting").Get<ReportingSettings>() ?? new ReportingSettings(),
        };
    }
}
