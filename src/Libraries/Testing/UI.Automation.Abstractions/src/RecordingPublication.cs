namespace _42.Testing.UI.Automation;

// A recording published to one case: the system and the case, the title of the set, the files as the system named
// them, whether the set of this commit was there already (nothing was uploaded), and the error that stopped its upload
// (the files uploaded before it are listed); a failure of one case leaves the others.
public sealed record RecordingPublication(string System, string CaseId, string Title, IReadOnlyList<string> Files, bool AlreadyPublished, string? Error = null);
