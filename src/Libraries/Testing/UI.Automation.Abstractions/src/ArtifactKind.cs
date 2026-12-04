namespace _42.Testing.UI.Automation;

public enum ArtifactKind
{
    Screenshot,
    Trace,
    Video,
    ConsoleLog,
    NetworkLog,
    Output,
    Other,

    // The captions and chapters of a recording (recording.vtt, chapters.vtt, recording.srt).
    Subtitles,

    // The timeline of a recording (timeline.json): its steps, actions and verifications on the video's clock.
    Timeline,

    // The QA review of a recording (review.json): each case step's verdict with its evidence and gaps.
    Review,
}
