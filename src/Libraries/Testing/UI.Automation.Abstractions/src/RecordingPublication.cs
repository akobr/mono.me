namespace _42.Testing.UI.Automation;

// A recording published to one case: the system and the case, the title of the set, the files as the system named
// them, and whether the set of this commit was there already (nothing was uploaded).
public sealed record RecordingPublication(string System, string CaseId, string Title, IReadOnlyList<string> Files, bool AlreadyPublished);
