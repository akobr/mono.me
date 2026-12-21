namespace _42.Testing.UI.Automation;

// The files of a recording set, in the order a publisher writes them: the captions, the chapters, the SRT, the
// timeline, the input and output models, the terminal's cast and log, the QA review and, last, the video, so that its
// presence means the set is complete (a terminal recording renders a video too). A file of a set is named <base name><suffix> (RecordingSetName):
// the video, the captions and the SRT share their base name, so a desktop player loads the captions next to the
// downloaded video.
public static class RecordingSetFiles
{
    public static RecordingSetFileKind Captions { get; } = new("recording.vtt", ".vtt", "captions (WebVTT)");

    public static RecordingSetFileKind Chapters { get; } = new("chapters.vtt", ".chapters.vtt", "chapters (WebVTT)");

    public static RecordingSetFileKind Srt { get; } = new("recording.srt", ".srt", "captions (SRT)");

    public static RecordingSetFileKind Timeline { get; } = new("timeline.json", ".timeline.json", "timeline");

    public static RecordingSetFileKind Input { get; } = new("input.json", ".input.json", "input model");

    public static RecordingSetFileKind Output { get; } = new("output.json", ".output.json", "output model");

    public static RecordingSetFileKind TerminalCast { get; } = new("recording.cast", ".cast", "terminal (asciicast)");

    public static RecordingSetFileKind TerminalLog { get; } = new("recording.log", ".log", "log");

    public static RecordingSetFileKind Review { get; } = new("review.json", ".review.json", "QA review");

    public static RecordingSetFileKind Video { get; } = new("recording.webm", ".webm", "video");

    // Every kind, in the order of writing: the video last. Declared after the kinds, because static properties are set in
    // their order.
    public static IReadOnlyList<RecordingSetFileKind> All { get; } = [Captions, Chapters, Srt, Timeline, Input, Output, TerminalCast, TerminalLog, Review, Video];

    // The kind of an artifact by its name, e.g. timeline.json; null for an artifact that is no part of a set.
    public static RecordingSetFileKind? ForArtifact(string artifactName)
    {
        ArgumentNullException.ThrowIfNull(artifactName);
        return All.FirstOrDefault(kind => string.Equals(kind.Artifact, artifactName, StringComparison.Ordinal));
    }

    // The kind of a file of a set by its suffix, e.g. .chapters.vtt; null for a suffix no kind has.
    public static RecordingSetFileKind? ForSuffix(string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        return All.FirstOrDefault(kind => string.Equals(kind.Suffix, suffix, StringComparison.OrdinalIgnoreCase));
    }
}
