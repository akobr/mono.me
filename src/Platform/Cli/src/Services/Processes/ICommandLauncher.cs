using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace _42.Platform.Cli.Services.Processes;

// The command that sform run starts. The run only prepares it: Program starts it once the host has ended, when nothing of
// sform handles Ctrl+C any more.
public interface ICommandLauncher
{
    // What Program starts; null when the run has nothing to start.
    ProcessStartInfo? Pending { get; }

    // The program and its arguments with the environment and the folder of sform; false with the reason when there is no
    // such program, or when it cannot get the arguments.
    bool TryPrepare(
        string program,
        IReadOnlyList<string> arguments,
        [NotNullWhen(true)] out ProcessStartInfo? command,
        [NotNullWhen(false)] out string? problem);

    void Launch(ProcessStartInfo command);
}
