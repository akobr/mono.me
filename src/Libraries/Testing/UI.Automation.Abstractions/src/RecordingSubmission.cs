namespace _42.Testing.UI.Automation;

// What a publisher gets of a recorded test: the test with its case links, the commit and when it was recorded (they name
// the published set, e.g. "Recording 2026-12-03 3a6b6db"), and the files: the video, the captions, the chapters, the SRT
// and the timeline, as the scope's artifacts (Video, Subtitles, Timeline).
public sealed record RecordingSubmission(TestIdentity Test, string Commit, DateTimeOffset RecordedAt, IReadOnlyList<TestArtifact> Files);
