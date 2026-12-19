using System.IO.Abstractions.TestingHelpers;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Storage;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Storage;

public sealed class RecordingStoreFactoryTests
{
    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private readonly MockFileSystem files = new();
    private readonly ListLogger logger = new();

    [Fact]
    public void Create_IsNull_WithoutRecordingStore()
    {
        RecordingStoreFactory.Create(Settings([]), [], EmptyServiceProvider.Instance, logger, files).ShouldBeNull();
    }

    [Fact]
    public async Task Create_MakesTheFolder_RelativeToTheSettingsDirectory_UnderThePrefix()
    {
        var settings = Settings(new Dictionary<string, string?>
        {
            ["Recording:Store:Kind"] = "folder",
            ["Recording:Store:Folder:Path"] = "recordings",
            ["Recording:Store:Prefix"] = "/cli/schemas/",
        });

        var store = RecordingStoreFactory.Create(settings, [], EmptyServiceProvider.Instance, logger, files).ShouldNotBeNull();
        await store.PutAsync("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm", new MemoryStream(Encoding.UTF8.GetBytes("video")), "video/webm", TestContext.Current.CancellationToken);

        store.Kind.ShouldBe("Folder");
        files.FileExists(files.Path.Combine(BaseDirectory, "recordings", "cli", "schemas", "SCH-TYP-06", "case-SCH-TYP-06-20261219-3a6b6db.webm")).ShouldBeTrue();
        (await store.ListAsync("SCH-TYP-06/", TestContext.Current.CancellationToken)).ShouldHaveSingleItem().Path.ShouldBe("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm");
        await using var opened = await store.OpenAsync("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm", TestContext.Current.CancellationToken);
        opened.Length.ShouldBe(5);
    }

    [Fact]
    public void Create_TakesTheRegisteredProviderOfTheKind_WithItsSection()
    {
        var provider = new FakeRecordingStoreProvider();
        var settings = Settings(new Dictionary<string, string?>
        {
            ["Recording:Store:Kind"] = "AzureBlob",
            ["Recording:Store:AzureBlob:ContainerUrl"] = "https://account.blob.core.windows.net/recordings",
        });

        var store = RecordingStoreFactory.Create(settings, [provider], EmptyServiceProvider.Instance, logger, files);

        store.ShouldBeSameAs(provider.Store);
        provider.Section.ShouldNotBeNull()["ContainerUrl"].ShouldBe("https://account.blob.core.windows.net/recordings");
    }

    [Fact]
    public void Create_Refuses_AnUnknownKind_AMissingPath_AndAProviderThatRefuses()
    {
        var refusing = new FakeRecordingStoreProvider { Refuse = "The container does not exist." };

        Should.Throw<UiAutomationSettingsException>(() => RecordingStoreFactory.Create(Settings(new Dictionary<string, string?> { ["Recording:Store:Kind"] = "Ftp" }), [refusing], EmptyServiceProvider.Instance, logger, files))
            .Errors.ShouldBe(["Recording:Store:Kind 'Ftp' names no recording store; use one of: Folder, AzureBlob."]);
        Should.Throw<UiAutomationSettingsException>(() => RecordingStoreFactory.Create(Settings(new Dictionary<string, string?> { ["Recording:Store:Kind"] = "Folder" }), [], EmptyServiceProvider.Instance, logger, files))
            .Errors.ShouldBe(["Recording:Store:Folder:Path is required by Recording:Store:Kind Folder: the folder of the recordings, relative to the directory of the test assembly."]);
        Should.Throw<UiAutomationSettingsException>(() => RecordingStoreFactory.Create(Settings(new Dictionary<string, string?> { ["Recording:Store:Kind"] = "AzureBlob", ["Recording:Store:AzureBlob:ContainerUrl"] = "https://account.blob.core.windows.net/recordings" }), [refusing], EmptyServiceProvider.Instance, logger, files))
            .Message.ShouldBe("Recording:Store:AzureBlob: The container does not exist.");
    }

    private static UiAutomationSettings Settings(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new UiAutomationSettings(configuration, BaseDirectory)
        {
            Recording = configuration.GetSection("Recording").Get<RecordingSettings>() ?? new RecordingSettings(),
        };
    }
}
