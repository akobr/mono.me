namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// The terminal of a recorded test without a browser (TestScope.Terminal, Recording:Enabled): the steps the scope starts,
// the commands the test runs (Run, from the tool's runner) and the verifications it makes (Verification, from its
// assertions), in the order they happen. At the end of the test the scope composes them into recording.cast on a paced
// clock (TerminalComposer), renders it into recording.webm and writes its timeline and captions. Nothing happens for a
// test that ran no command. Thread-safe.
public sealed class TerminalRecorder
{
    private readonly object gate = new();
    private readonly List<TerminalEntry> entries = [];

    public IReadOnlyList<TerminalEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return entries.ToArray();
            }
        }
    }

    // Whether the test ran a command: only then is there a recording.
    public bool HasRuns
    {
        get
        {
            lock (gate)
            {
                return entries.Any(entry => entry.Kind == TerminalEntryKind.Run);
            }
        }
    }

    // A finished run of the tool; its command line and lines are redacted when the recording is composed.
    public void Run(TerminalRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        Add(new TerminalEntry(TerminalEntryKind.Run, Run: run));
    }

    // A check the test made, as a sentence ("sform succeeded", "the output contains \"rst.x\""), whether it held, and
    // the reason when it did not; a caption of the recording.
    public void Verification(string text, bool passed, string? error = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Add(new TerminalEntry(TerminalEntryKind.Verification, Text: text.Trim(), Passed: passed, Error: error));
    }

    // The start of a step; the scope marks each step it starts (TestScope.StepAsync).
    public void Step(RecordedStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        Add(new TerminalEntry(TerminalEntryKind.Step, Step: step));
    }

    private void Add(TerminalEntry entry)
    {
        lock (gate)
        {
            entries.Add(entry);
        }
    }
}
