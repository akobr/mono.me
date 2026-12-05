namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// A line a command printed, plain (no escape sequences), and when: the time since the command started. Stream names
// where it went when that is known: "out", "err", or "tty" (the screen of a terminal).
public sealed record TerminalLine(TimeSpan At, string Text, string? Stream = null);
