using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Settings;

// The checks of Recording:Store when the settings load, also outside recording mode.
public sealed class RecordingStoreSettingsTests
{
    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    [Fact]
    public void Load_BindsTheStore()
    {
        var settings = Load("""{ "Kind": "Folder", "Prefix": "cli/", "Folder": { "Path": "recordings" } }""", new FakeSetup());

        var store = settings.Recording.Store;
        store.IsConfigured.ShouldBeTrue();
        store.Kind.ShouldBe("Folder");
        store.NormalizedPrefix.ShouldBe("cli");
        store.Folder.Path.ShouldBe("recordings");
    }

    [Theory]
    [InlineData("""{ "Kind": "Ftp" }""", "Recording:Store:Kind 'Ftp' names no recording store; use one of: Folder.")]
    [InlineData("""{ "Kind": "AzureBlob", "AzureBlob": { "ContainerUrl": "https://account.blob.core.windows.net/recordings" } }""", "Recording:Store:Kind 'AzureBlob' names no recording store; use one of: Folder. AzureBlob needs the store provider of the package 42.Testing.UI.Automation.Storage.AzureBlob in IUiAutomationSetup.RecordingStoreProviders.")]
    [InlineData("""{ "Kind": "Folder" }""", "Recording:Store:Folder:Path is required by Recording:Store:Kind Folder: the folder of the recordings, relative to the directory of the test assembly.")]
    [InlineData("""{ "Folder": { "Path": "recordings" } }""", "Recording:Store:Kind is required when Recording:Store is set: Folder, or a kind of the setup's RecordingStoreProviders (e.g. AzureBlob).")]
    [InlineData("""{ "Kind": "Folder", "Prefix": "cli/../up", "Folder": { "Path": "recordings" } }""", "Recording:Store:Prefix 'cli/../up' must be names separated by '/', none empty, '.' or '..', and none with '\\', ':' or *?\"<>|.")]
    public void Load_RefusesAStoreThatCannotBeMade(string store, string error)
    {
        var exception = Should.Throw<UiAutomationSettingsException>(() => Load(store, new FakeSetup()));

        exception.Errors.ShouldBe([error]);
    }

    [Fact]
    public void Load_RefusesAnAzureBlobStoreWithoutAContainer_OrWithAContainerUrlThatIsNoUrl_AndMasksItsQuery()
    {
        var setup = new FakeSetup { RecordingStoreProviders = [new FakeRecordingStoreProvider()] };

        Should.Throw<UiAutomationSettingsException>(() => Load("""{ "Kind": "AzureBlob" }""", setup)).Errors.ShouldBe(
            ["Recording:Store:AzureBlob:ContainerUrl (with DefaultAzureCredential) or Recording:Store:AzureBlob:ConnectionString (only in the user secrets or UITESTS_Recording__Store__AzureBlob__ConnectionString) is required by Recording:Store:Kind AzureBlob."]);
        var exception = Should.Throw<UiAutomationSettingsException>(() => Load("""{ "Kind": "AzureBlob", "AzureBlob": { "ContainerUrl": "recordings?sv=2025-01-05&sig=c2FzLXNlY3JldA%3D%3D" } }""", setup));
        exception.Errors.ShouldBe(["Recording:Store:AzureBlob:ContainerUrl must be an absolute http or https URL; it is 'recordings?***'."]);
        Should.Throw<UiAutomationSettingsException>(() => Load("""{ "Kind": "AzureBlob", "AzureBlob": { "ConnectionString": "UseDevelopmentStorage=true" } }""", setup)).Errors.ShouldBe(
            ["Recording:Store:AzureBlob:Container is required with Recording:Store:AzureBlob:ConnectionString alone: a connection string names the account, not the container."]);
        Load("""{ "Kind": "AzureBlob", "AzureBlob": { "ConnectionString": "UseDevelopmentStorage=true", "Container": "recordings" } }""", setup).Recording.Store.AzureBlob.Container.ShouldBe("recordings");
    }

    [Fact]
    public void Load_WithoutASetup_LeavesAnotherKindToTheSession()
    {
        Load("""{ "Kind": "Ftp" }""", setup: null).Recording.Store.Kind.ShouldBe("Ftp");
    }

    private static UiAutomationSettings Load(string store, IUiAutomationSetup? setup)
    {
        var files = new MockFileSystem();
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData($$"""
            { "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Recording": { "Store": {{store}} } }
            """));

        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
            Setup = setup,
        });
    }
}
