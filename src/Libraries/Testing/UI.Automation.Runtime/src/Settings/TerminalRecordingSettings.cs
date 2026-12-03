namespace _42.Testing.UI.Automation.Runtime.Settings;

// Recording:Terminal: how a test without a browser that runs a command-line tool is recorded (TestScope.Terminal): its
// runs, steps and verifications composed on a paced clock into recording.cast (asciicast v2), and rendered into
// recording.webm in Chromium. The clock is the recording's own: each command is typed, the output keeps its real
// rhythm with no pause longer than MaxIdleMs, and each verification holds the frame for VerificationMs.
public sealed class TerminalRecordingSettings
{
    // The terminal's size in characters.
    public int Columns { get; set; } = 100;

    public int Rows { get; set; } = 26;

    // The prompt before each typed command.
    public string Prompt { get; set; } = "$ ";

    // The time per typed character of a command, and the most a command takes to type (a long one is typed faster).
    public int TypingMs { get; set; } = 30;

    public int MaxTypingMs { get; set; } = 1500;

    // The pause after a command is typed, before its output.
    public int CommandPauseMs { get; set; } = 300;

    // The longest pause between two lines of output; a longer wait of the real run is cut to it.
    public int MaxIdleMs { get; set; } = 800;

    // The pause after a run's output, before the next command.
    public int RunPauseMs { get; set; } = 600;

    // How long each verification holds the frame, so its caption can be read.
    public int VerificationMs { get; set; } = 700;

    // The pause at the start of the recording, before the first command.
    public int LeadMs { get; set; } = 500;
}
