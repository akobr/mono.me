namespace _42.Testing.UI.Automation.Runtime.Recording;

// SourceHash: a hash of the test's source, set by the recording tooling when it knows it.
public sealed record TimelineTest(string Id, string Class, string Method, string DisplayName, IReadOnlyList<TimelineCase> Cases, string? SourceHash = null);
