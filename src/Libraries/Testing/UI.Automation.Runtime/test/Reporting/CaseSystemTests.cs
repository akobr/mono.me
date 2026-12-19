using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Storage;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Reporting;

public sealed class CaseSystemTests
{
    private readonly FakeCaseProvider testiny = new("Testiny");
    private readonly FakeCaseProvider repository = new("Repository");

    [Fact]
    public void Resolve_IsTheOneConfiguredSystemThatReadsCases()
    {
        var reporter = new FakeReporterProvider("Reporter");
        var setup = new FakeSetup { TestManagementProviders = [reporter, testiny, repository] };
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Reporter:ApiKey"] = "key", ["Reporting:Testiny:ProjectId"] = "7" });

        var caseSystem = CaseSystem.Resolve(settings, setup);

        caseSystem.System.ShouldBe("Testiny");
        caseSystem.Provider.ShouldBeSameAs(testiny);
        caseSystem.Section.Path.ShouldBe("Reporting:Testiny");
        caseSystem.ReadsCases.ShouldBeTrue();
        caseSystem.ReadsRecordings.ShouldBeTrue();
    }

    [Fact]
    public void Resolve_IsAmbiguous_WithTwoConfiguredSystemsThatReadCases_AndReportingCaseSystemChoosesOne()
    {
        var setup = new FakeSetup { TestManagementProviders = [testiny, repository] };
        var values = new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "7", ["Reporting:Repository:CasesPath"] = "cases" };

        var exception = Should.Throw<UiAutomationSettingsException>(() => CaseSystem.Resolve(Settings(values), setup));
        values["Reporting:CaseSystem"] = "repository";
        var chosen = CaseSystem.Resolve(Settings(values), setup);

        exception.Message.ShouldBe("Reporting:CaseSystem is not set, and 2 configured systems read cases: Testiny, Repository; set Reporting:CaseSystem to the system whose cases the tools read.");
        chosen.Provider.ShouldBeSameAs(repository);
    }

    [Fact]
    public void Find_IsNull_WithoutAConfiguredSystem_AndResolveSaysWhatToConfigure()
    {
        var setup = new FakeSetup { TestManagementProviders = [new FakeReporterProvider("Reporter"), testiny] };
        var settings = Settings([]);

        CaseSystem.Find(settings, setup).ShouldBeNull();
        Should.Throw<UiAutomationSettingsException>(() => CaseSystem.Resolve(settings, setup)).Message
            .ShouldBe("No system reads the cases of the tests: configure Reporting:<System> of one of: Testiny, or set Reporting:CaseSystem.");
        Should.Throw<UiAutomationSettingsException>(() => CaseSystem.Resolve(settings, new FakeSetup())).Message
            .ShouldBe("No system reads the cases of the tests: the setup registers no test management provider that reads cases (ITestCaseStepSourceProvider).");
    }

    [Fact]
    public void Find_RefusesAReportingCaseSystemThatNamesNoProvider_OrOneThatReadsNoCases()
    {
        var setup = new FakeSetup { TestManagementProviders = [new FakeReporterProvider("Reporter"), testiny] };

        Should.Throw<UiAutomationSettingsException>(() => CaseSystem.Find(Settings(new Dictionary<string, string?> { ["Reporting:CaseSystem"] = "TestRail" }), setup)).Message
            .ShouldBe("Reporting:CaseSystem names 'TestRail', but no test management provider of the setup has that system; registered: Reporter, Testiny.");
        Should.Throw<UiAutomationSettingsException>(() => CaseSystem.Find(Settings(new Dictionary<string, string?> { ["Reporting:CaseSystem"] = "Reporter" }), setup)).Message
            .ShouldBe("Reporting:CaseSystem names 'Reporter', whose provider reads neither cases nor recordings.");
    }

    [Fact]
    public void CreateStepSource_AndCreateRecordingSource_GetTheSection_TheConfiguration_AndTheRecordingStore()
    {
        var directory = AppContext.BaseDirectory;
        var setup = new FakeSetup { TestManagementProviders = [repository] };
        var settings = Settings(
            new Dictionary<string, string?>
            {
                ["Reporting:Repository:CasesPath"] = "cases",
                ["Recording:Store:Kind"] = "Folder",
                ["Recording:Store:Folder:Path"] = "recordings",
            },
            directory);
        var caseSystem = CaseSystem.Resolve(settings, setup);

        caseSystem.CreateStepSource().ShouldBeSameAs(repository.Steps);
        repository.Section.ShouldNotBeNull()["CasesPath"].ShouldBe("cases");
        caseSystem.CreateRecordingSource().ShouldBeSameAs(repository.Recordings);

        var services = repository.Services.ShouldNotBeNull();
        services.GetService(typeof(IConfiguration)).ShouldBeSameAs(settings.Configuration);
        services.GetService(typeof(IRecordingStore)).ShouldBeOfType<FolderRecordingStore>().Root.ShouldBe(Path.GetFullPath("recordings", directory));
    }

    [Fact]
    public void CreateRecordingSource_Refuses_WhenTheCaseSystemReadsNoRecordings()
    {
        var steps = new FakeStepSource.Provider(new FakeStepSource("Testiny", new Dictionary<string, IReadOnlyList<TestCaseStep>>()));
        var caseSystem = CaseSystem.Resolve(Settings(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "7" }), new FakeSetup { TestManagementProviders = [steps] });

        caseSystem.ReadsRecordings.ShouldBeFalse();
        Should.Throw<UiAutomationSettingsException>(caseSystem.CreateRecordingSource).Message
            .ShouldBe("The case system Testiny (Reporting:CaseSystem) reads no recordings: its provider is no ITestRecordingSourceProvider.");
    }

    [Fact]
    public void NormalizeCaseId_IsTheProvidersOwn()
    {
        var setup = new FakeSetup { TestManagementProviders = [new DigitsProvider()] };
        var caseSystem = CaseSystem.Resolve(Settings(new Dictionary<string, string?> { ["Reporting:Digits:ProjectId"] = "7" }), setup);

        caseSystem.NormalizeCaseId("TC-12").ShouldBe("12");
        caseSystem.NormalizeCaseId("SCH-TYP-06").ShouldBeNull();
    }

    // A system whose cases are at hand names a case by its own id for an alias too; its step source is made once.
    [Fact]
    public void CanonicalCaseId_OfASystemWhoseCasesAreAtHand_ResolvesAnAlias()
    {
        var local = new LocalProvider();
        var caseSystem = CaseSystem.Resolve(Settings(new Dictionary<string, string?> { ["Reporting:Local:CasesPath"] = "cases" }), new FakeSetup { TestManagementProviders = [local] });

        caseSystem.ReadsLocalCases.ShouldBeTrue();
        caseSystem.CanonicalCaseId("491").ShouldBe("SCH-TYP-06");
        caseSystem.CanonicalCaseId(" SCH-TYP-06 ").ShouldBe("SCH-TYP-06");
        caseSystem.CanonicalCaseId("SCH-ZZZ-01").ShouldBe("SCH-ZZZ-01");
        local.Created.ShouldBe(1);
    }

    // Another system's canonical id is its NormalizeCaseId, and its step source (which may need a secret) is not made.
    [Fact]
    public void CanonicalCaseId_OfASystemWhoseCasesAreNotAtHand_IsNormalizeCaseId()
    {
        var caseSystem = CaseSystem.Resolve(Settings(new Dictionary<string, string?> { ["Reporting:Digits:ProjectId"] = "7" }), new FakeSetup { TestManagementProviders = [new DigitsProvider()] });

        caseSystem.ReadsLocalCases.ShouldBeFalse();
        caseSystem.CanonicalCaseId("TC-12").ShouldBe("12");
        caseSystem.CanonicalCaseId("SCH-TYP-06").ShouldBeNull();
    }

    private static UiAutomationSettings Settings(Dictionary<string, string?> values, string? directory = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new UiAutomationSettings(configuration, directory ?? AppContext.BaseDirectory)
        {
            Reporting = configuration.GetSection("Reporting").Get<ReportingSettings>() ?? new ReportingSettings(),
            Recording = configuration.GetSection("Recording").Get<RecordingSettings>() ?? new RecordingSettings(),
        };
    }

    // A system whose ids are the digits of TC-<digits>, as Testiny's.
    private sealed class DigitsProvider : ITestCaseStepSourceProvider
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

    // A system whose cases are files at hand, as repository mode's: SCH-TYP-06 with the alias 491.
    private sealed class LocalProvider : ITestCaseStepSourceProvider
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

    private sealed class LocalCases : ILocalTestCaseStepSource
    {
        public string System => "Local";

        public string? FindCaseId(string id)
        {
            return id.Trim() is "SCH-TYP-06" or "491" ? "SCH-TYP-06" : null;
        }

        public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<TestCaseStep>>(FindCaseId(testCaseId) is null ? [] : [new TestCaseStep(1, "Run it", "It runs")]);
        }
    }
}
