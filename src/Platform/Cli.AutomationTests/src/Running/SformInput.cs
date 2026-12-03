namespace _42.Platform.Cli.AutomationTests.Running;

// What a test sent to a run (its standard input, or the keyboard of its terminal), and when: the time since the start. A
// key a test pressed is its name in brackets ("[Down]"), not its escape sequence.
public sealed record SformInput(string Text, TimeSpan At);
