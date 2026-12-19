using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime.Settings;

// The Recording section: a narrated video of each test with a page (Playwright's screencast), and its timeline. The
// test's steps (TestScope.StepAsync) become title cards and chapters, its actions get a cursor and labels, and the
// verifications the trace recorded become captions: recording.webm, recording.vtt, chapters.vtt, recording.srt and
// timeline.json in the test's artifacts. Local browsers only. Pace the actions with Browser:SlowMoMs (the recording
// profile sets it); Execution:Video is not used while recording.
public sealed class RecordingSettings
{
    public bool Enabled { get; set; }

    // The largest frame of the video; the page keeps its aspect ratio inside it (a phone's portrait page too).
    public int Width { get; set; } = 1280;

    public int Height { get; set; } = 800;

    // The quality of the frames, 0 to 100.
    public int Quality { get; set; } = 80;

    // A cursor, a dot at the action point and the action's label on every action of the test. Off for a test that signs
    // in itself (it types a password); TestScope.HideActionsAsync hides them around any other secret.
    public bool ShowActions { get; set; } = true;

    public AnnotatePosition ActionPosition { get; set; } = AnnotatePosition.Bottom;

    // How long an action's label stays.
    public int ActionDurationMs { get; set; } = 800;

    // A title card at the start of each step: its title and, when the case's system has it, the step's expected result.
    // The test waits while the card shows: ChapterDurationMs, plus ChapterDurationPerCharacterMs per character of the
    // expected result, at most MaxChapterDurationMs. Off, the video shows no card and no StepHoldMs, so it is shorter;
    // the steps stay in the captions, the chapters and the timeline, the expected results in the timeline.
    public bool ChapterCards { get; set; } = true;

    public int ChapterDurationMs { get; set; } = 1200;

    public int ChapterDurationPerCharacterMs { get; set; } = 30;

    public int MaxChapterDurationMs { get; set; } = 4000;

    // The pause before the next step's card, so the captions of a step's last verifications show over the step itself;
    // only with ChapterCards.
    public int StepHoldMs { get; set; } = 700;

    // The pause on the last frame before the recording stops.
    public int EndHoldMs { get; set; } = 1500;

    // The least time a caption of a verification stays on screen; a burst of them is stacked, not cut short.
    public int MinCaptionMs { get; set; } = 1200;

    // A test without a browser that records a terminal (a command-line tool's runs, TestScope.Terminal).
    public TerminalRecordingSettings Terminal { get; set; } = new();

    // A QA review of each recorded test that passed (review.json): the checks that need no model, and a reviewer's
    // verdict per case step (Recording:Review:<Name>, e.g. Anthropic).
    public RecordingReviewSettings Review { get; set; } = new();

    // A file of the tests to record (recording-selection.json, written by the consuming project's selector); every other
    // test is skipped as not selected. Relative paths are resolved against the settings' directory. Null records all.
    public string? Tests { get; set; }

    // Publishes each recording of a test that passed to the cases it links, through the test management providers that
    // keep recordings (ITestRecordingPublisherProvider), and lists them in recordings.jsonl of the run. Needs Commit.
    public bool Publish { get; set; }

    // Where recordings are kept apart from a test management system: a folder or a kind of the setup's
    // RecordingStoreProviders. Read whenever Kind is set, also outside recording mode.
    public RecordingStoreSettings Store { get; set; } = new();

    // The commit, branch and pull request the recordings are of: in the timeline and the name of a published set. The
    // recording script sets them; the run's git values (GITHUB_SHA, …) when unset.
    public string? Commit { get; set; }

    public string? Branch { get; set; }

    public string? PullRequest { get; set; }

    // The chapter duration of a card whose expected result has the given length.
    public int ChapterDuration(int expectedLength)
    {
        var duration = (long)ChapterDurationMs + ((long)Math.Max(expectedLength, 0) * ChapterDurationPerCharacterMs);

        // MaxChapterDurationMs is the documented ceiling, also below the base duration.
        return (int)Math.Clamp(duration, 0, Math.Max(MaxChapterDurationMs, 0));
    }
}
