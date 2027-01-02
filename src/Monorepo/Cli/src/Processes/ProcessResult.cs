namespace _42.Monorepo.Cli.Processes;

/// <summary>
/// What a program has returned and written.
/// </summary>
public sealed record ProcessResult(int ExitCode, string Output, string Error)
{
    public bool IsSuccess => ExitCode == 0;
}
