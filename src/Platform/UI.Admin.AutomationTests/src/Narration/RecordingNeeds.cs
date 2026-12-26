using System.Globalization;
using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// recording-needs.json (RECORDING_NEEDS of RecordingSelectionUpdate): what a recording run needs, for the checks of the
// recording script (scripts/Record-Tests.ps1) before it records. CaseSystem is the system whose cases the run reads
// (Reporting:CaseSystem); Publishers are the systems that publish its recordings, as Recording:Publish takes them (the
// providers that keep recordings and whose Reporting:<System> section exists); Store is the recording store of
// Recording:Store, null without one; Project is the id of the case system's project (Reporting:<System>:ProjectId,
// Testiny's), null for a system without one: the script's links to the recording player name it when the project's key is
// not known. No secret is in it: a container's URL without its query.
public sealed record RecordingNeeds(
    [property: JsonPropertyName("caseSystem")] string CaseSystem,
    [property: JsonPropertyName("publishers")] IReadOnlyList<string> Publishers,
    [property: JsonPropertyName("store")] RecordingNeeds.StoreNeeds? Store,
    [property: JsonPropertyName("project")] long? Project = null)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static RecordingNeeds Of(UiAutomationSettings settings, string caseSystem, IReadOnlyList<ITestManagementProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(caseSystem);
        ArgumentNullException.ThrowIfNull(providers);

        var publishers = providers.OfType<ITestRecordingPublisherProvider>()
            .Where(provider => settings.Configuration.GetSection($"Reporting:{provider.System}").Exists())
            .Select(provider => provider.System)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        long? project = long.TryParse(settings.Configuration[$"Reporting:{caseSystem}:ProjectId"], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        return new RecordingNeeds(caseSystem, publishers, StoreOf(settings), project);
    }

    public static RecordingNeeds Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return JsonSerializer.Deserialize<RecordingNeeds>(fileSystem.File.ReadAllText(path), Options)
            ?? throw new InvalidDataException($"{path} holds no recording needs.");
    }

    public void Write(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        fileSystem.File.WriteAllText(path, JsonSerializer.Serialize(this, Options).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
    }

    private static StoreNeeds? StoreOf(UiAutomationSettings settings)
    {
        var store = settings.Recording.Store;
        if (!store.IsConfigured)
        {
            return null;
        }

        var kind = store.Kind!.Trim();
        if (string.Equals(kind, RecordingStoreSettings.FolderKind, StringComparison.OrdinalIgnoreCase))
        {
            return new StoreNeeds(RecordingStoreSettings.FolderKind, string.IsNullOrWhiteSpace(store.Folder.Path) ? null : settings.ResolvePath(store.Folder.Path), null, false);
        }

        if (string.Equals(kind, RecordingStoreSettings.AzureBlobKind, StringComparison.OrdinalIgnoreCase))
        {
            var blob = store.AzureBlob;
            var url = Uri.TryCreate(blob.ContainerUrl?.Trim(), UriKind.Absolute, out var parsed) ? parsed : null;

            // A connection string or a SAS in the URL signs the requests itself; otherwise the store signs in with
            // DefaultAzureCredential, e.g. the Azure CLI's sign-in.
            var signsIn = string.IsNullOrWhiteSpace(blob.ConnectionString) && !HasSas(url);
            return new StoreNeeds(RecordingStoreSettings.AzureBlobKind, null, url?.GetLeftPart(UriPartial.Path), signsIn);
        }

        return new StoreNeeds(kind, null, null, false);
    }

    private static bool HasSas(Uri? url)
    {
        return url is not null && url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Any(pair => pair.StartsWith("sig=", StringComparison.OrdinalIgnoreCase));
    }

    // The recording store: its kind; a folder's full path, as the tests resolve it (Recording:Store:Folder:Path); a
    // container's URL without its query (Recording:Store:AzureBlob:ContainerUrl); and whether it signs in with the Azure
    // identity (DefaultAzureCredential: no connection string and no SAS).
    public sealed record StoreNeeds(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("path")] string? Path,
        [property: JsonPropertyName("location")] string? Location,
        [property: JsonPropertyName("azureSignIn")] bool AzureSignIn);
}
