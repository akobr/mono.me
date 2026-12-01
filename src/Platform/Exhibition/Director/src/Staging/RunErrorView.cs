namespace _42.Platform.Exhibition.Director.Staging;

// Why a run failed: the step it failed at (null when it was not a step), a code and a fixed text of the Director.
// What the platform answered is in the record of that step.
public sealed record RunErrorView(string? Step, string Code, string Message)
{
    // The platform turned the write of a step down.
    public const string StepRejected = "StepRejected";

    // The platform took a write that it had to refuse.
    public const string StepNotRefused = "StepNotRefused";

    // The platform did not answer, also after the attempts were sent again.
    public const string PlatformUnavailable = "PlatformUnavailable";

    // The platform no longer lets the machine of the Director write.
    public const string PlatformDenied = "PlatformDenied";

    // The stage could not be put back to its baseline before the run.
    public const string StageNotReset = "StageNotReset";

    // The platform turned a restore down.
    public const string RestoreRejected = "RestoreRejected";

    public static RunErrorView Create(string? step, string code)
    {
        var message = code switch
        {
            StepRejected => "The platform turned this write down, so the run stopped.",
            StepNotRefused => "The platform took a write it was meant to refuse, so the run stopped.",
            PlatformUnavailable => "The platform did not answer in time, so the run stopped.",
            PlatformDenied => "The platform no longer lets the Director write. The stage is closed until that is fixed.",
            StageNotReset => "The stage could not be reset for this scenario, so the run never began.",
            _ => "The platform turned the restore down. The scenario rests until the Director starts again.",
        };

        return new RunErrorView(step, code, message);
    }
}
