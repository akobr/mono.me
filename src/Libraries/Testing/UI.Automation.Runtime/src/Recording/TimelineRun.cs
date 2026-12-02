namespace _42.Testing.UI.Automation.Runtime.Recording;

public sealed record TimelineRun(
    string RunId,
    string? Commit,
    string? Branch,
    string? Target,
    string? Profile,
    string? Browser,
    string? Device,
    TimelineSize? Viewport,
    DateTimeOffset StartedAt,
    int Attempt);
