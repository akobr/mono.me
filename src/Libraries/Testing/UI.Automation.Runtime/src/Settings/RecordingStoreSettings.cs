using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Settings;

// Recording:Store: where recordings are kept apart from a test management system, e.g. by the repository provider's
// publisher. Kind is Folder (built in: Recording:Store:Folder:Path) or a kind of the setup's RecordingStoreProviders,
// such as AzureBlob (Recording:Store:AzureBlob:ContainerUrl or :ConnectionString); each kind reads its section
// Recording:Store:<Kind>. Prefix: the folder of the store under which the runtime keeps every file. When Kind is set,
// the services a provider gets answer IRecordingStore.
public sealed class RecordingStoreSettings
{
    public const string FolderKind = "Folder";

    public const string AzureBlobKind = "AzureBlob";

    public string? Kind { get; set; }

    // '/'-separated names, e.g. recordings/cli; none by default.
    public string? Prefix { get; set; }

    public FolderStoreSettings Folder { get; set; } = new();

    public AzureBlobStoreSettings AzureBlob { get; set; } = new();

    // Not a setting: left out of the settings' description (Describe), as is NormalizedPrefix.
    [JsonIgnore]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Kind);

    // The prefix without the slashes around it; empty without one.
    [JsonIgnore]
    public string NormalizedPrefix => Prefix?.Trim().Trim('/') ?? string.Empty;
}
