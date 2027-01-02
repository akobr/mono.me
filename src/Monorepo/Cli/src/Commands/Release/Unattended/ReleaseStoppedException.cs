using System;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// A command without questions ends here. The message is for the user, and the exit code for the pipeline.
/// </summary>
public sealed class ReleaseStoppedException(int exitCode, string message) : Exception(message)
{
    public int ExitCode { get; } = exitCode;

    public static ReleaseStoppedException WrongInput(string message) => new(ExitCodes.ERROR_WRONG_INPUT, message);

    public static ReleaseStoppedException WrongPlace(string message) => new(ExitCodes.ERROR_WRONG_PLACE, message);

    public static ReleaseStoppedException Aborted(string message) => new(ExitCodes.WARNING_ABORTED, message);

    public static ReleaseStoppedException NothingToDo(string message) => new(ExitCodes.WARNING_NO_WORK_NEEDED, message);
}
