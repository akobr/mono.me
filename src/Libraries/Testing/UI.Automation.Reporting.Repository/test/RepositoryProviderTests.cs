using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryProviderTests
{
    private static readonly TestRunDescriptor Run = new("20261219-101500-abcd", "Run", null, new DateTimeOffset(2026, 12, 19, 10, 15, 0, TimeSpan.Zero), new Dictionary<string, string> { [TestRunProperties.Sha] = "3a6b6db0123456789" });

    private readonly RepositoryProvider provider = new(CaseFiles.BaseDirectory);

    [Fact]
    public void System_IsRepository_AndInstanceReadsCasesNextToTheTestAssembly()
    {
        provider.System.ShouldBe("Repository");
        RepositoryProvider.Instance.BaseDirectory.ShouldBe(AppContext.BaseDirectory);
        provider.CasesPathOf(new RepositoryOptions(), new MockFileSystem()).ShouldBe(CaseFiles.Root);
    }

    [Theory]
    [InlineData("SCH-TYP-06", "SCH-TYP-06")]
    [InlineData(" 491 ", "491")]
    [InlineData("two words", null)]
    [InlineData("", null)]
    public void NormalizeCaseId_IsTheTrimmedIdOfACase(string id, string? expected)
    {
        provider.NormalizeCaseId(id).ShouldBe(expected);
        ((ITestManagementProvider)provider).NormalizeCaseId(id).ShouldBe(expected);
    }

    [Fact]
    public async Task StepSource_ReadsTheCasesOfCasesPath_ByIdAndAlias()
    {
        var services = Services(CaseFiles.Folder((CaseFiles.ExamplePath, CaseFiles.Example)));
        var source = provider.CreateStepSource(services, Section(("CaseUrlTemplate", "https://github.com/akobr/mono.me/blob/main/cases/{Path}")));

        source.System.ShouldBe("Repository");
        var byAlias = (await source.GetCaseAsync("491", TestContext.Current.CancellationToken)).ShouldNotBeNull();
        byAlias.Id.ShouldBe("SCH-TYP-06");
        byAlias.Title.ShouldStartWith("`schema type restore --version`");
        byAlias.Url.ShouldBe(new Uri("https://github.com/akobr/mono.me/blob/main/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md"));
        byAlias.Steps.Count.ShouldBe(2);
        byAlias.Preconditions.ShouldBe("- A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.");
        (await source.GetStepsAsync("SCH-TYP-06", TestContext.Current.CancellationToken)).Count.ShouldBe(2);
        (await source.GetCaseAsync("SCH-TYP-07", TestContext.Current.CancellationToken)).ShouldBeNull();
        (await source.GetStepsAsync("SCH-TYP-07", TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task StepSource_OfAFileThatDoesNotParse_HasNoSteps_AndLogsItsProblemOnce()
    {
        var logger = new ListLogger();
        var files = CaseFiles.Folder(
            ("Schemas/SchemaListTests/SCH-LST-01.md", "---\nid: SCH-LST-01\ntitle: A case\n---\n\n## Steps\n\n2. Run it.\n"),
            ("Schemas/SchemaListTests/SCH-LST-02.md", "no front matter"));
        var services = Services(files).With<Microsoft.Extensions.Logging.ILoggerFactory>(logger);

        var source = provider.CreateStepSource(services, Section(("CasesPath", "cases")));
        var other = provider.CreateStepSource(services, Section(("CasesPath", "cases")));

        var listed = (await source.GetCaseAsync("SCH-LST-01", TestContext.Current.CancellationToken)).ShouldNotBeNull();
        listed.Title.ShouldBe("A case");
        listed.Steps.ShouldBeEmpty();
        var broken = (await other.GetCaseAsync("SCH-LST-02", TestContext.Current.CancellationToken)).ShouldNotBeNull();
        broken.Title.ShouldBeNull();
        broken.Steps.ShouldBeEmpty();

        // Read once for the session's services: each problem is one warning, naming the file and its line.
        logger.Warnings.Count.ShouldBe(2);
        logger.Warnings[0].ShouldContain("Schemas/SchemaListTests/SCH-LST-01.md");
        logger.Warnings[0].ShouldContain("at line 8");
    }

    [Fact]
    public void Sources_RefuseAnUnknownPlaceholder()
    {
        var exception = Should.Throw<InvalidOperationException>(() => provider.CreateStepSource(Services(new MockFileSystem()), Section(("CaseUrlTemplate", "https://example.com/{Case}"))));

        exception.Message.ShouldStartWith("CaseUrlTemplate has the unknown placeholder {Case}");
    }

    [Fact]
    public void Publisher_AndRecordingSource_WithoutARecordingStore_NameRecordingStore()
    {
        var services = Services(new MockFileSystem());

        Should.Throw<InvalidOperationException>(() => provider.CreateRecordingPublisher(services, Section()))
            .Message.ShouldBe("Repository mode publishes the recordings into the recording store, and Recording:Store is not configured; set Recording:Store:Kind to Folder (with Recording:Store:Folder:Path) or to a registered kind such as AzureBlob (with Recording:Store:AzureBlob:ContainerUrl).");
        Should.Throw<InvalidOperationException>(() => provider.CreateRecordingSource(services, Section()))
            .Message.ShouldStartWith("Repository mode reads the recordings from the recording store, and Recording:Store is not configured");
    }

    [Fact]
    public void Reporter_WithoutRuns_WritesNothing_AndWithRunsNeedsAStore()
    {
        var services = Services(new MockFileSystem());

        var reporter = provider.Create(services, Section(), Run).ShouldBeOfType<RepositoryRunReporter>();
        reporter.System.ShouldBe("Repository");

        Should.Throw<InvalidOperationException>(() => provider.Create(services, Section(("Runs", "true")), Run))
            .Message.ShouldStartWith("Repository mode writes the runs (Reporting:Repository:Runs) into the recording store, and Recording:Store is not configured");
    }

    [Fact]
    public void Reporter_TakesTheCommitOfRecordingCommit_ElseTheRunsSha()
    {
        var store = new MemoryRecordingStore();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Recording:Commit"] = "fedcba9876" }).Build();

        var fromSha = provider.Create(Services(new MockFileSystem()).With<IRecordingStore>(store), Section(("Runs", "true")), Run).ShouldBeOfType<RepositoryRunReporter>();
        var fromSetting = provider.Create(Services(new MockFileSystem()).With<IRecordingStore>(store).With<IConfiguration>(configuration), Section(("Runs", "true")), Run).ShouldBeOfType<RepositoryRunReporter>();

        fromSha.Commit.ShouldBe("3a6b6db");
        fromSetting.Commit.ShouldBe("fedcba9");
    }

    [Fact]
    public async Task RecordingSource_ListsAndOpensTheSetsOfTheCase_ByAlias()
    {
        var store = new MemoryRecordingStore();
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261218-1111111.webm", "old", DateTimeOffset.Parse("2026-12-18T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-2222222.timeline.json", "{}", DateTimeOffset.Parse("2026-12-19T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-2222222.webm", "new", DateTimeOffset.Parse("2026-12-19T10:00:01Z", System.Globalization.CultureInfo.InvariantCulture));
        store.Add("SCH-TYP-07/case-SCH-TYP-07-20261219-2222222.webm", "other");
        var services = Services(CaseFiles.Folder((CaseFiles.ExamplePath, CaseFiles.Example))).With<IRecordingStore>(store);

        var source = provider.CreateRecordingSource(services, Section());
        var sets = await source.ListAsync("491", TestContext.Current.CancellationToken);

        sets.Select(set => set.BaseName).ShouldBe(["case-SCH-TYP-06-20261219-2222222", "case-SCH-TYP-06-20261218-1111111"]);
        sets[0].System.ShouldBe("Repository");
        sets[0].Complete.ShouldBeTrue();
        sets[0].Files.Select(file => file.Suffix).ShouldBe([".timeline.json", ".webm"]);
        await using var video = await source.OpenAsync(sets[0].Find(RecordingSetFiles.Video)!, TestContext.Current.CancellationToken);
        (await new StreamReader(video).ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldBe("new");

        // An id of no case file is taken as it is; one that cannot name a case has no sets.
        (await source.ListAsync("SCH-TYP-07", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        (await source.ListAsync("two words", TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    private static FakeServices Services(IFileSystem fileSystem)
    {
        return new FakeServices().With(fileSystem);
    }

    private static IConfigurationSection Section(params (string Key, string Value)[] values)
    {
        var data = values.ToDictionary(value => $"Reporting:Repository:{value.Key}", value => (string?)value.Value);
        data.TryAdd("Reporting:Repository:CasesPath", "cases");
        return new ConfigurationBuilder().AddInMemoryCollection(data).Build().GetSection("Reporting:Repository");
    }
}
