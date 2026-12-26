using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// What a recording run needs (RecordingNeeds, for the checks of scripts/Record-Tests.ps1), from settings in memory: the
// systems that publish, the project of the case system, and a recording store with no secret of it in the file.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class RecordingNeedsTests
{
    private readonly MockFileSystem files = new();

    [Test]
    public async Task Testiny_PublishesWhenItsSectionIsThere_AndNoStoreIsNeeded()
    {
        var needs = Needs(new() { ["UITESTS_Reporting__Testiny__ProjectId"] = "1" });
        var without = Needs(new());

        await Assert.That(needs.Publishers).IsEquivalentTo(["Testiny"]);
        await Assert.That(needs.Project).IsEqualTo(1);
        await Assert.That(needs.Store).IsNull();
        await Assert.That(without.Publishers).IsEmpty();
        await Assert.That(without.Project).IsNull();
    }

    [Test]
    public async Task AFolderStore_IsItsFullPath_AsTheTestsResolveIt()
    {
        var needs = Needs(new() { ["UITESTS_Recording__Store__Kind"] = "Folder", ["UITESTS_Recording__Store__Folder__Path"] = "recordings" });

        await Assert.That(needs.Store).IsEqualTo(new RecordingNeeds.StoreNeeds("Folder", Path.GetFullPath("recordings", AppContext.BaseDirectory), null, false));
    }

    [Test]
    public async Task AnAzureBlobStore_SignsInWithoutASasOrAConnectionString_AndLeavesOutTheQuery()
    {
        const string Url = "https://account.blob.core.windows.net/recordings";
        var signIn = Needs(new() { ["UITESTS_Recording__Store__Kind"] = "AzureBlob", ["UITESTS_Recording__Store__AzureBlob__ContainerUrl"] = Url });
        var sas = Needs(new() { ["UITESTS_Recording__Store__Kind"] = "AzureBlob", ["UITESTS_Recording__Store__AzureBlob__ContainerUrl"] = $"{Url}?sv=2024-11-04&sp=rl&sig=c2VjcmV0" });
        var connection = Needs(new()
        {
            ["UITESTS_Recording__Store__Kind"] = "AzureBlob",
            ["UITESTS_Recording__Store__AzureBlob__ContainerUrl"] = Url,
            ["UITESTS_Recording__Store__AzureBlob__ConnectionString"] = "AccountName=account;AccountKey=c2VjcmV0",
        });

        await Assert.That(signIn.Store).IsEqualTo(new RecordingNeeds.StoreNeeds("AzureBlob", null, Url, true));
        await Assert.That(sas.Store).IsEqualTo(new RecordingNeeds.StoreNeeds("AzureBlob", null, Url, false));
        await Assert.That(connection.Store).IsEqualTo(new RecordingNeeds.StoreNeeds("AzureBlob", null, Url, false));

        sas.Write(files, "/needs-sas.json");
        connection.Write(files, "/needs-connection.json");
        await Assert.That(files.File.ReadAllText("/needs-sas.json")).DoesNotContain("c2VjcmV0");
        await Assert.That(files.File.ReadAllText("/needs-connection.json")).DoesNotContain("c2VjcmV0");
    }

    [Test]
    public async Task TheFile_ReadsBackAsItWasWritten()
    {
        var needs = new RecordingNeeds("Testiny", ["Testiny", "Repository"], new RecordingNeeds.StoreNeeds("Folder", "/recordings", null, false), 1);

        needs.Write(files, "/recording-needs.json");
        var read = RecordingNeeds.Read(files, "/recording-needs.json");

        await Assert.That(read.CaseSystem).IsEqualTo("Testiny");
        await Assert.That(read.Publishers).IsEquivalentTo(["Testiny", "Repository"]);
        await Assert.That(read.Store).IsEqualTo(needs.Store);
        await Assert.That(read.Project).IsEqualTo(1);
        await Assert.That(files.File.ReadAllText("/recording-needs.json")).Contains("\"azureSignIn\": false");
    }

    private RecordingNeeds Needs(Dictionary<string, string?> variables)
    {
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = AppContext.BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = variables,
        });

        return RecordingNeeds.Of(settings, "Testiny", ToolSettings.Providers);
    }
}
