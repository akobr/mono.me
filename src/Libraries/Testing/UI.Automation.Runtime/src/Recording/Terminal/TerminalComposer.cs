using System.Globalization;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// Puts a recorded terminal (TerminalRecorder's entries) on the recording's own clock, so the video shows what the test
// did at a pace people can follow, whatever the real waits between the runs were:
//   - LeadMs of an empty terminal first;
//   - a step is a marker where it starts;
//   - a run is the prompt and its command typed (TypingMs a character, MaxTypingMs at most), CommandPauseMs, then its
//     lines with their real gaps cut to MaxIdleMs, then RunPauseMs; its action spans the typing and the output;
//   - a verification is a caption that holds the frame for VerificationMs.
// Command lines, lines and verifications pass through redact.
public static class TerminalComposer
{
    public const string RunAction = "run";
    public const string VerifyAction = "verify";

    public static TerminalComposition Compose(IReadOnlyList<TerminalEntry> entries, TerminalRecordingSettings settings, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(settings);
        redact ??= static text => text ?? string.Empty;

        var cast = new List<CastEvent>();
        var starts = new List<double>();
        var events = new List<ComposedEvent>();
        double time = settings.LeadMs;
        int? step = null;

        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case TerminalEntryKind.Step when entry.Step is { } started:
                    starts.Add(time);
                    step = starts.Count - 1;
                    cast.Add(new CastEvent(time, "m", redact(started.Label)));
                    break;

                case TerminalEntryKind.Run when entry.Run is { } run:
                    var start = time;
                    var command = redact(run.CommandLine).Trim();
                    cast.Add(new CastEvent(time, "o", settings.Prompt));
                    var perCharacter = command.Length == 0 ? 0 : Math.Min(settings.TypingMs, settings.MaxTypingMs / (double)command.Length);
                    foreach (var character in command.EnumerateRunes())
                    {
                        time += perCharacter;
                        cast.Add(new CastEvent(time, "o", character.ToString()));
                    }

                    cast.Add(new CastEvent(time, "o", "\r\n"));
                    time += settings.CommandPauseMs;
                    var previous = TimeSpan.Zero;
                    foreach (var line in run.Lines)
                    {
                        var gap = Math.Clamp((line.At - previous).TotalMilliseconds, 0, settings.MaxIdleMs);
                        previous = line.At > previous ? line.At : previous;
                        time += gap;
                        cast.Add(new CastEvent(time, "o", redact(line.Text).Replace("\r", string.Empty, StringComparison.Ordinal) + "\r\n"));
                    }

                    events.Add(new ComposedEvent(step, new TimelineEvent(
                        CallText.ActionKind,
                        RunAction,
                        "the terminal",
                        command,
                        start,
                        time,
                        true,
                        Value: string.Create(CultureInfo.InvariantCulture, $"exit {run.ExitCode}"))));
                    time += settings.RunPauseMs;
                    break;

                case TerminalEntryKind.Verification when entry.Text is { } text:
                    events.Add(new ComposedEvent(step, new TimelineEvent(
                        CallText.VerificationKind,
                        VerifyAction,
                        "the run",
                        redact(text),
                        time,
                        time,
                        entry.Passed,
                        Error: entry.Error is null ? null : redact(entry.Error))));
                    time += settings.VerificationMs;
                    break;
            }
        }

        return new TerminalComposition(cast, starts, events, time);
    }
}
