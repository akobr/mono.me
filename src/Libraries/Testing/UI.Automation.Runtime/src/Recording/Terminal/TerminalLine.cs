namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// A line a command printed, plain (no escape sequences), and when: the time since the command started.
public sealed record TerminalLine(TimeSpan At, string Text);
