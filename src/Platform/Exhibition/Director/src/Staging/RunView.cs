namespace _42.Platform.Exhibition.Director.Staging;

// A run as the SPA follows it. Whose run it is, is not part of it: the SPA keeps the id that its own start returned.
// Restoring is true while restores are on their way: in the state Restoring, and for a failed run whose restore is
// still tried.
public sealed record RunView(
    string Id,
    string Scenario,
    RunState State,
    bool Restoring,
    DateTimeOffset StartedAt,
    DateTimeOffset? AppliedAt,
    DateTimeOffset? RestoresAt,
    DateTimeOffset? RestoredAt,
    RunErrorView? Error,
    IReadOnlyList<RunStepView> Steps);
