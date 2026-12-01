namespace _42.Platform.Exhibition.Director.Staging;

// The answer of the stage to a start: the run, or why there is none. Stage is set for a busy stage, Limit for a
// limit, Detail for an unavailable platform or scenario.
internal sealed record StartResult(StartStatus Status, RunView? Run = null, StageView? Stage = null, LimitRefusal? Limit = null, string? Detail = null);
