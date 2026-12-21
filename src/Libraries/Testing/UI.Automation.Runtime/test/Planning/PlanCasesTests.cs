using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Planning;

// DigitsProvider stands for Testiny (ids are digits, read without settings), LocalProvider for repository mode (case
// files at hand: SCH-TYP-06 with the alias 491).
public sealed class PlanCasesTests
{
    private readonly DigitsProvider digits = new();
    private readonly LocalProvider local = new();
    private readonly ListLogger logger = new();

    [Fact]
    public void Of_AnExternalId_NeedsNoSection()
    {
        var cases = Cases([digits], []);

        Text(cases.Of([new TestCaseLink("TC-491", null)])).ShouldBe("Digits: 491");
    }

    [Fact]
    public void Of_AnAlias_IsTheCaseOfTheLocalProvider_WhenItsSectionExists()
    {
        var cases = Cases([digits, local], new() { ["Reporting:Local:CasesPath"] = "cases" });

        Text(cases.Of([new TestCaseLink("491", null)])).ShouldBe("Digits: 491; Local: SCH-TYP-06");
        Text(cases.Of([new TestCaseLink("SCH-TYP-06", null)])).ShouldBe("Local: SCH-TYP-06");
        local.Created.ShouldBe(1);
    }

    // Without its section nobody knows the case files, and its NormalizeCaseId would take 491 as its own.
    [Fact]
    public void Of_DoesNotAskALocalProvider_WithoutItsSection()
    {
        var cases = Cases([digits, local], []);

        Text(cases.Of([new TestCaseLink("491", null)])).ShouldBe("Digits: 491");
        local.Created.ShouldBe(0);
    }

    [Fact]
    public void Of_GivesALinkNobodyTook_ToTheFirstProviderWhoseNormalizeCaseIdTakesIt()
    {
        var second = new LocalProvider("Second");

        Text(Cases([digits, local, second], []).Of([new TestCaseLink("SCH-TYP-06", null)])).ShouldBe("Local: SCH-TYP-06");
        Text(Cases([digits, local], new() { ["Reporting:Local:CasesPath"] = "cases" }).Of([new TestCaseLink("SCH-ZZZ-01", null)])).ShouldBe("Local: SCH-ZZZ-01");
        second.Created.ShouldBe(0);
    }

    // So no link disappears from the plan, and a misspelled id is easy to find.
    [Fact]
    public void Of_KeepsALinkNoProviderTakes_UnderItsOwnSystem_OrUnknown()
    {
        var cases = Cases([digits], []);

        Text(cases.Of([new TestCaseLink("SCH-TYP-06", null)])).ShouldBe($"{PlanCases.UnknownSystem}: SCH-TYP-06");
        Text(cases.Of([new TestCaseLink("X-1", "TestRail")])).ShouldBe("TestRail: X-1");
        Text(cases.Of([new TestCaseLink("TC-x", "digits")])).ShouldBe("Digits: TC-x");
    }

    [Fact]
    public void Of_AsksOnlyTheSystemOfALinkRestrictedToOne()
    {
        var cases = Cases([digits, local], new() { ["Reporting:Local:CasesPath"] = "cases" });

        Text(cases.Of([new TestCaseLink("491", "Local")])).ShouldBe("Local: SCH-TYP-06");
        Text(cases.Of([new TestCaseLink("491", "Digits")])).ShouldBe("Digits: 491");
    }

    [Fact]
    public void Of_ListsAnIdOnce_AndSortsTheSystemsAndIds()
    {
        var cases = Cases([local, digits], new() { ["Reporting:Local:CasesPath"] = "cases" });

        var of = cases.Of([new TestCaseLink("492", "Digits"), new TestCaseLink("491", null), new TestCaseLink("TC-491", null)]);

        of.Keys.ShouldBe(["Digits", "Local"]);
        of["Digits"].ShouldBe(["491", "492"]);
        of["Local"].ShouldBe(["SCH-TYP-06"]);
        cases.Of([]).ShouldBeEmpty();
    }

    // The provider then counts as one without its section.
    [Fact]
    public void Of_WarnsOnce_AboutAStepSourceThatThrows()
    {
        var refusing = new LocalProvider { Refuse = "CasesPath must not be empty." };
        var cases = Cases([digits, refusing], new() { ["Reporting:Local:CasesPath"] = string.Empty, ["Reporting:Local:Runs"] = "false" });

        Text(cases.Of([new TestCaseLink("491", null)])).ShouldBe("Digits: 491");
        Text(cases.Of([new TestCaseLink("SCH-TYP-06", null)])).ShouldBe("Local: SCH-TYP-06");

        refusing.Created.ShouldBe(1);
        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The plan has no ids of Local: CasesPath must not be empty."));
    }

    [Fact]
    public void Of_WarnsOnce_AboutCasesThatCannotBeRead()
    {
        var failing = new LocalProvider { FindFails = new IOException("The folder cases cannot be read.") };
        var cases = Cases([digits, failing], new() { ["Reporting:Local:CasesPath"] = "cases" });

        Text(cases.Of([new TestCaseLink("491", null)])).ShouldBe("Digits: 491");
        Text(cases.Of([new TestCaseLink("491", null)])).ShouldBe("Digits: 491");

        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The plan has no ids of Local: The folder cases cannot be read."));
    }

    [Fact]
    public void Of_MakesTheStepSourceWithTheSection_AndTheRunsConfiguration()
    {
        var recording = new RecordingProvider("Cases");
        var settings = Settings(new() { ["Reporting:Cases:CasesPath"] = "cases" });

        new PlanCases(settings, new AutomationSessionOptions { TestManagementProviders = [recording], Logger = logger }).Of([new TestCaseLink("1", null)]);

        recording.Section.ShouldNotBeNull()["CasesPath"].ShouldBe("cases");
        var services = recording.Services.ShouldNotBeNull();
        services.GetService(typeof(IConfiguration)).ShouldBeSameAs(settings.Configuration);
        services.GetService(typeof(IRecordingStore)).ShouldBeNull();
    }

    private static string Text(IReadOnlyDictionary<string, IReadOnlyList<string>> cases)
    {
        return string.Join("; ", cases.Select(pair => $"{pair.Key}: {string.Join(", ", pair.Value)}"));
    }

    private static UiAutomationSettings Settings(Dictionary<string, string?> values)
    {
        return new UiAutomationSettings(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), AppContext.BaseDirectory);
    }

    private PlanCases Cases(IReadOnlyList<ITestManagementProvider> providers, Dictionary<string, string?> values)
    {
        return new PlanCases(Settings(values), new AutomationSessionOptions { TestManagementProviders = providers, Logger = logger });
    }

    // A local provider that keeps the services and the section it was given.
    private sealed class RecordingProvider(string system) : ITestCaseStepSourceProvider
    {
        public string System { get; } = system;

        public bool ReadsLocalCases => true;

        public IServiceProvider? Services { get; private set; }

        public IConfiguration? Section { get; private set; }

        public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
        {
            Services = services;
            Section = section;
            return new LocalCases(System);
        }
    }
}
