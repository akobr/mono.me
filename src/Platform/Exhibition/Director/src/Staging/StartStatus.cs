namespace _42.Platform.Exhibition.Director.Staging;

// What became of the request to start a run.
internal enum StartStatus
{
    Started,
    ScenarioNotFound,
    PlatformUnavailable,
    StageBusy,
    ScenarioUnavailable,
    Limited,
}
