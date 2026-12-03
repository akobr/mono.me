namespace _42.Testing.UI.Automation.Runtime.Recording;

// Where the test is written: its file relative to the repository root and the line of its method, as the recording's
// selection gave them; a player links the test's source at the recorded commit with them.
public sealed record TimelineSource(string Path, int? Line);
