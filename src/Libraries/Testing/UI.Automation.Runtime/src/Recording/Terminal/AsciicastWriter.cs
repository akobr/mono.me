using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// recording.cast: an asciicast v2 file (https://docs.asciinema.org/manual/asciicast/v2/) of a composed terminal, for
// asciinema play and other players: a header line, then one JSON array per event, [seconds, kind, data].
public static class AsciicastWriter
{
    // Readable text (a step's "·", accents); quotes and control characters are still escaped.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(TerminalComposition composition, int columns, int rows, string title, DateTimeOffset startedAt)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(title);

        var builder = new StringBuilder();
        builder.Append(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["version"] = 2,
            ["width"] = columns,
            ["height"] = rows,
            ["timestamp"] = startedAt.ToUnixTimeSeconds(),
            ["duration"] = Math.Round(composition.DurationMs / 1000, 3),
            ["title"] = title,
            ["env"] = new Dictionary<string, string> { ["TERM"] = "xterm-256color", ["SHELL"] = "/bin/sh" },
        }, Json)).Append('\n');

        foreach (var item in composition.Cast)
        {
            builder
                .Append('[')
                .Append((item.Ms / 1000).ToString("0.000", CultureInfo.InvariantCulture))
                .Append(", ")
                .Append(JsonSerializer.Serialize(item.Kind, Json))
                .Append(", ")
                .Append(JsonSerializer.Serialize(item.Data, Json))
                .Append("]\n");
        }

        return builder.ToString();
    }
}
