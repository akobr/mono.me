namespace _42.Testing.UI.Automation.Runtime.Recording;

// SourceHash: a hash of the test's source, and Source: its file and line; both set by the recording tooling when it knows
// them.
public sealed record TimelineTest(
    string Id,
    string Class,
    string Method,
    string DisplayName,
    IReadOnlyList<TimelineCase> Cases,
    string? SourceHash = null,
    TimelineSource? Source = null);
