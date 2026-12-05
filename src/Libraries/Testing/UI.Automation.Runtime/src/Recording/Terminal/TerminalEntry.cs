namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// One thing a recorded terminal test did, in order: a step it started, a command it ran, or a verification it made
// (its sentence, whether it held, and why not).
public sealed record TerminalEntry(TerminalEntryKind Kind, RecordedStep? Step = null, TerminalRun? Run = null, string? Text = null, bool Passed = true, string? Error = null);
