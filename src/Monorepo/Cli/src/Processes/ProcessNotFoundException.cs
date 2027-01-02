using System;

namespace _42.Monorepo.Cli.Processes;

/// <summary>
/// A program cannot be started, usually because it is not installed.
/// </summary>
public sealed class ProcessNotFoundException(string program, Exception innerException)
    : Exception($"The program '{program}' cannot be started: {innerException.Message}", innerException)
{
    public string Program { get; } = program;
}
