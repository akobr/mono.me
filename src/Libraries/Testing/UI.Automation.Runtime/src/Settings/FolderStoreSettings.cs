namespace _42.Testing.UI.Automation.Runtime.Settings;

// Recording:Store:Folder: the recording store in a folder (Recording:Store:Kind Folder).
public sealed class FolderStoreSettings
{
    // Relative to the directory of the test assembly, like Execution:ArtifactsPath; e.g. recordings.
    public string? Path { get; set; }
}
