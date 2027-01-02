using System;

namespace _42.Monorepo.Cli.Processes;

/// <summary>
/// A program cannot be started, usually because it is not installed.
/// </summary>
public sealed class ProcessNotFoundException(string program, Exception? innerException = null)
    : Exception($"The program '{program}' cannot be started: {innerException?.Message ?? "no folder of the variable PATH has it."}", innerException)
{
    public string Program { get; } = program;
}
