namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// A finished run of a command-line tool in a recorded test: the command line as it is typed (e.g. "sform story get
// rst.x"), the lines it printed (its standard output and error in the order they arrived, or its terminal's screen),
// its exit code and how long it took.
public sealed record TerminalRun(string CommandLine, IReadOnlyList<TerminalLine> Lines, int ExitCode, TimeSpan Duration);
