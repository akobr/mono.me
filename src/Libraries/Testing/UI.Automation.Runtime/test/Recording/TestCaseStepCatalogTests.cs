using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class TestCaseStepCatalogTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<TestCaseStep>> Cases = new Dictionary<string, IReadOnlyList<TestCaseStep>>
    {
        ["2"] = [new TestCaseStep(1, "Open the page", "The grid is shown"), new TestCaseStep(2, "Click Bulk create", "The dialog opens")],
    };

    private readonly ListLogger logger = new();

    [Fact]
    public async Task FindAsync_ReadsEachCaseOnce_FromTheSourceTheLinkAppliesTo()
    {
        var testiny = new FakeStepSource("Testiny", Cases);
        var other = new FakeStepSource("TestRail", Cases);
        var catalog = new TestCaseStepCatalog([other, testiny], logger);
        var test = TestData.Identity("Bulk", new TestCaseLink("2", "Testiny"));

        var second = await catalog.FindAsync(test, 2, TestContext.Current.CancellationToken);
        var first = await catalog.FindAsync(test, 1, TestContext.Current.CancellationToken);
        var missing = await catalog.FindAsync(test, 9, TestContext.Current.CancellationToken);

        second.ShouldBe(new TestCaseStep(2, "Click Bulk create", "The dialog opens"));
        first.ShouldNotBeNull().ExpectedResult.ShouldBe("The grid is shown");
        missing.ShouldBeNull();
        testiny.Reads.ShouldBe(1);
        other.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task FindAsync_IsNull_WhenTheCaseCannotBeRead_AndWarnsOnce()
    {
        var source = new FakeStepSource("Testiny", Cases) { Fail = new HttpRequestException("Testiny is down") };
        var catalog = new TestCaseStepCatalog([source], logger);
        var test = TestData.Identity("Bulk", new TestCaseLink("2", null));

        (await catalog.FindAsync(test, 1, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await catalog.FindAsync(test, 2, TestContext.Current.CancellationToken)).ShouldBeNull();

        source.Reads.ShouldBe(1);
        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The steps of Testiny case 2 could not be read, so its recording shows no expected results: Testiny is down"));
    }

    [Fact]
    public void Create_TakesTheStepSourcesOfTheConfiguredSystems_Only()
    {
        var configured = new FakeStepSource.Provider(new FakeStepSource("Testiny", Cases));
        var unconfigured = new FakeStepSource.Provider(new FakeStepSource("TestRail", Cases));
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "1" });

        var catalog = TestCaseStepCatalog.Create(settings, [new FakeReporterProvider(), unconfigured, configured], EmptyServiceProvider.Instance, logger);

        catalog.ShouldNotBeNull().Sources.ShouldHaveSingleItem().System.ShouldBe("Testiny");
        configured.Section.ShouldNotBeNull()["ProjectId"].ShouldBe("1");
        unconfigured.Section.ShouldBeNull();
    }

    [Fact]
    public void Create_IsNull_WithoutASource_AndWarnsAboutAProviderThatRefuses()
    {
        var refusing = new FakeStepSource.Provider(new FakeStepSource("Testiny", Cases)) { Refuse = "ApiKey is empty." };
        var settings = Settings(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "1" });

        TestCaseStepCatalog.Create(settings, [refusing], EmptyServiceProvider.Instance, logger).ShouldBeNull();
        TestCaseStepCatalog.Create(Settings([]), [new FakeStepSource.Provider(new FakeStepSource("Testiny", Cases))], EmptyServiceProvider.Instance, logger).ShouldBeNull();

        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The steps of Testiny cases are not read, so the recordings show no expected results: ApiKey is empty."));
    }

    private static UiAutomationSettings Settings(Dictionary<string, string?> values)
    {
        return new UiAutomationSettings(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), AppContext.BaseDirectory);
    }
}
