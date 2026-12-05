using System.Globalization;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// recording.log: the whole record of a terminal recording as plain text, in the order it happened and with the real
// times (unlike the cast's paced clock): each step, each command with its working directory and the names of its
// variables, what the test sent to it and every line it printed with the time since the command started and its
// stream, its exit code and duration, and each verification with its reason when it failed. Everything shown passes
// through redact.
public static class TerminalLog
{
    public static string Write(IReadOnlyList<TerminalEntry> entries, string title, DateTimeOffset startedAt, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(title);
        redact ??= static text => text ?? string.Empty;

        var builder = new StringBuilder()
            .Append("# ").Append(redact(title)).Append('\n')
            .Append("# Recorded ").Append(startedAt.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture))
            .Append("; times since each command started; known secrets are ***.\n");

        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case TerminalEntryKind.Step when entry.Step is { } step:
                    builder.Append('\n').Append("== ").Append(redact(step.Label)).Append(" ==\n");
                    break;

                case TerminalEntryKind.Run when entry.Run is { } run:
                    builder.Append('\n').Append("$ ").Append(redact(run.CommandLine).Trim()).Append('\n');
                    if (run.WorkingDirectory is { Length: > 0 } directory)
                    {
                        builder.Append("  in ").Append(redact(directory)).Append('\n');
                    }

                    if (run.Variables is { Count: > 0 } variables)
                    {
                        builder.Append("  with ").Append(string.Join(", ", variables)).Append('\n');
                    }

                    var lines = run.Lines.Select(line => (line.At, Stream: line.Stream ?? "out", line.Text))
                        .Concat((run.Input ?? []).Select(input => (input.At, Stream: "in", Text: Visible(redact(input.Text)))))
                        .OrderBy(line => line.At)
                        .ThenBy(line => line.Stream == "in" ? 0 : 1);
                    foreach (var (at, stream, text) in lines)
                    {
                        builder.Append(string.Create(CultureInfo.InvariantCulture, $"[{at.TotalSeconds,7:0.000} s {stream,3}] "))
                            .Append(redact(text))
                            .Append('\n');
                    }

                    builder.Append(string.Create(CultureInfo.InvariantCulture, $"exit {run.ExitCode} after {run.Duration.TotalSeconds:0.0} s\n"));
                    break;

                case TerminalEntryKind.Verification when entry.Text is { } text:
                    builder.Append(entry.Passed ? "✔ " : "✘ ").Append(redact(text));
                    if (!entry.Passed && entry.Error is { Length: > 0 } error)
                    {
                        builder.Append(" — ").Append(redact(error));
                    }

                    builder.Append('\n');
                    break;
            }
        }

        return builder.ToString();
    }

    // Sent text with its line ends and controls shown: "my-app⏎", "\u0003" as "^C"; a CRLF is one Enter, two line ends
    // are two. Called on redacted text, so a secret with a control character is masked before it is rewritten.
    private static string Visible(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in text.Replace("\r\n", "\n", StringComparison.Ordinal))
        {
            builder.Append(character switch
            {
                '\r' or '\n' => "⏎",
                '\t' => "⇥",
                < ' ' => $"^{(char)(character + '@')}",
                _ => character.ToString(),
            });
        }

        return builder.ToString();
    }
}
