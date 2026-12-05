using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The views of a timeline: recording.vtt (WebVTT captions: each step on the top line for its whole time, each
// verification at the bottom from the moment it was decided), chapters.vtt (one WebVTT chapter per step) and
// recording.srt (the captions for desktop players: one cue per interval, with the step and the verifications shown in
// it, because many players handle overlapping SRT cues badly). A verification's caption stays at least minCaptionMs;
// at most maxLines of them show at once, and a burst waits for a free line instead of being cut short. What the test
// does before its first step (the preparation of its data) is the chapter "Preparation". A quoted value longer than
// MaxQuotedLength (a generated key) is shortened in the middle in the captions; timeline.json keeps it whole.
public static partial class CaptionWriter
{
    public const int DefaultMaxLines = 3;

    public const string PreparationLabel = "Preparation";

    public const int MaxQuotedLength = 40;

    // Boundaries of the SRT closer than this become one, so no cue lasts a few milliseconds.
    private const double SnapMs = 100;

    public static string Captions(RecordingTimeline timeline, int minCaptionMs, int maxLines = DefaultMaxLines)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        var builder = new StringBuilder("WEBVTT\n\n");
        builder.Append("NOTE Steps and verifications of ").Append(Clean(timeline.Test.DisplayName)).Append(", from timeline.json (").Append(timeline.Schema).Append(")\n\n");

        // WebVTT needs the cues in the order of their start: the steps (on the top line, with the preparation) and the verifications together,
        // a step first when both start at once.
        var cues = ChapterCues(timeline).Select(chapter => (chapter.StartMs, chapter.EndMs, Settings: " line:0 align:center", chapter.Text, Order: 0))
            .Concat(VerificationCues(timeline, minCaptionMs, maxLines).Select(cue => (cue.StartMs, cue.EndMs, Settings: string.Empty, cue.Text, Order: 1)))
            .OrderBy(cue => cue.StartMs)
            .ThenBy(cue => cue.Order);
        foreach (var cue in cues)
        {
            builder.Append(Vtt(cue.StartMs)).Append(" --> ").Append(Vtt(cue.EndMs)).Append(cue.Settings).Append('\n')
                .Append(Escape(cue.Text)).Append("\n\n");
        }

        return builder.ToString();
    }

    public static string Chapters(RecordingTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        var builder = new StringBuilder("WEBVTT\n\n");
        foreach (var chapter in ChapterCues(timeline))
        {
            builder.Append(Vtt(chapter.StartMs)).Append(" --> ").Append(Vtt(chapter.EndMs)).Append('\n')
                .Append(Escape(chapter.Text)).Append("\n\n");
        }

        return builder.ToString();
    }

    public static string Srt(RecordingTimeline timeline, int minCaptionMs, int maxLines = DefaultMaxLines)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        var verifications = VerificationCues(timeline, minCaptionMs, maxLines);
        var chapters = ChapterCues(timeline);
        var bounds = chapters.SelectMany(chapter => new[] { chapter.StartMs, chapter.EndMs })
            .Concat(verifications.SelectMany(cue => new[] { cue.StartMs, cue.EndMs }))
            .Order()
            .ToList();

        var snapped = new List<double>();
        foreach (var bound in bounds)
        {
            if (snapped.Count == 0 || bound - snapped[^1] >= SnapMs)
            {
                snapped.Add(bound);
            }
        }

        var entries = new List<Cue>();
        for (var index = 0; index + 1 < snapped.Count; index++)
        {
            var (from, to) = (snapped[index], snapped[index + 1]);
            var middle = (from + to) / 2;
            var lines = chapters.Where(chapter => chapter.StartMs <= middle && middle < chapter.EndMs).Select(chapter => chapter.Text)
                .Concat(verifications.Where(cue => cue.StartMs <= middle && middle < cue.EndMs).Select(cue => cue.Text))
                .ToList();
            if (lines.Count == 0)
            {
                continue;
            }

            var text = string.Join('\n', lines);
            if (entries.Count > 0 && entries[^1].Text == text && Math.Abs(entries[^1].EndMs - from) < 1)
            {
                entries[^1] = entries[^1] with { EndMs = to };
            }
            else
            {
                entries.Add(new Cue(from, to, text));
            }
        }

        var builder = new StringBuilder();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            builder.Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append(Srt(entry.StartMs)).Append(" --> ").Append(Srt(entry.EndMs)).Append('\n')
                .Append(Clean(entry.Text)).Append("\n\n");
        }

        return builder.ToString();
    }

    // The caption of each verification, from the moment it was decided (its end), at least minCaptionMs long, with at
    // most maxLines on screen at a time; a caption never starts before the one before it (one that waited for a line).
    internal static IReadOnlyList<Cue> VerificationCues(RecordingTimeline timeline, int minCaptionMs, int maxLines = DefaultMaxLines)
    {
        maxLines = Math.Max(1, maxLines);
        var duration = timeline.Video.DurationMs;
        var cues = new List<Cue>();
        var active = new List<double>();
        var previousStart = double.NegativeInfinity;
        foreach (var item in timeline.AllEvents.Where(item => item.IsVerification).OrderBy(item => item.EndMs))
        {
            var start = Math.Max(item.EndMs, previousStart);
            active.RemoveAll(end => end <= start);
            while (active.Count >= maxLines)
            {
                var earliest = active.Min();
                active.Remove(earliest);
                start = Math.Max(start, earliest);
                active.RemoveAll(end => end <= start);
            }

            var end = start + Math.Max(minCaptionMs, 1);
            if (duration > 0)
            {
                end = Math.Min(end, Math.Max(duration, start + 1));
            }

            active.Add(end);
            previousStart = start;
            cues.Add(new Cue(start, end, Shorten(item.Caption)));
        }

        return cues;
    }

    // The steps, and the preparation before the first step when the test did something there.
    internal static IReadOnlyList<Cue> ChapterCues(RecordingTimeline timeline)
    {
        var chapters = timeline.Steps.Select(step => new Cue(step.StartMs, step.EndMs, step.Label)).ToList();
        if (timeline.Steps.Count > 0 && timeline.Steps[0].StartMs > 0 && timeline.Events.Any(item => item.StartMs < timeline.Steps[0].StartMs))
        {
            chapters.Insert(0, new Cue(0, timeline.Steps[0].StartMs, PreparationLabel));
        }

        return chapters;
    }

    // A quoted value longer than MaxQuotedLength keeps its start and its end around an ellipsis.
    internal static string Shorten(string caption)
    {
        const int kept = (MaxQuotedLength - 1) / 2;
        return QuotedValue().Replace(caption, match =>
        {
            var value = match.Groups["value"].Value;
            if (value.Length <= MaxQuotedLength)
            {
                return match.Value;
            }

            // Cut between characters, never inside a surrogate pair (an emoji keeps both halves or neither).
            var head = char.IsHighSurrogate(value[kept - 1]) ? kept - 1 : kept;
            var tail = char.IsLowSurrogate(value[^kept]) ? kept - 1 : kept;
            return $"\"{value[..head]}…{value[^tail..]}\"";
        });
    }

    private static string Vtt(double milliseconds)
    {
        return TimeSpan.FromMilliseconds(Math.Max(0, Math.Round(milliseconds))).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
    }

    private static string Srt(double milliseconds)
    {
        return TimeSpan.FromMilliseconds(Math.Max(0, Math.Round(milliseconds))).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
    }

    // A cue's text may not hold "-->" nor an empty line.
    private static string Clean(string text)
    {
        var lines = text.Replace("-->", "→", StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n')
            .Where(line => line.Trim().Length > 0);
        return string.Join('\n', lines);
    }

    private static string Escape(string text)
    {
        return Clean(text).Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
    }

    [GeneratedRegex("\"(?<value>[^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedValue();

    internal sealed record Cue(double StartMs, double EndMs, string Text);
}
