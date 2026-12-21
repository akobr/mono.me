namespace _42.Testing.UI.Automation.Runtime.Models;

// A finished run of a command: its streams as plain text, or its screen when it ran in a terminal (a pseudo terminal
// merges the streams into the screen, so the output model keeps the screen alone then).
public sealed record CommandOutput(string CommandLine, int ExitCode, string StdOut, string StdErr, string? Screen = null);
