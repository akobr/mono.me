namespace _42.Testing.UI.Automation;

// A file of a recording set as a source lists it: its name (case-<id>-<yyyyMMdd>-<commit>[-<variant>]<suffix>,
// RecordingSetName), its suffix, its size in bytes, and what the source needs to open it (Locator): a blob id in
// Testiny, a path in a recording store.
public sealed record RecordingSetFile(string Name, string Suffix, long Size, string Locator)
{
    // The file of a set with this name, its suffix read from the name; null for a name that is not one of a set.
    public static RecordingSetFile? FromName(string name, long size, string locator)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(locator);

        return RecordingSetName.TryParse(name, out var parsed) && parsed.Suffix.Length > 0
            ? new RecordingSetFile(name, parsed.Suffix, size, locator)
            : null;
    }
}
