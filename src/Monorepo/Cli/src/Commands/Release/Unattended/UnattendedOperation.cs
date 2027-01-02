using System;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers.Output;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The base of what runs without questions: every end has a message and an exit code.
/// </summary>
public abstract class UnattendedOperation(PlainOutput output)
{
    protected PlainOutput Output { get; } = output;

    protected async Task<int> RunAsync(Func<Task> operation)
    {
        try
        {
            await operation();
            return ExitCodes.SUCCESS;
        }
        catch (ReleaseStoppedException exception) when (exception.ExitCode is ExitCodes.WARNING_NO_WORK_NEEDED)
        {
            Output.WriteLine(exception.Message);
            return exception.ExitCode;
        }
        catch (ReleaseStoppedException exception)
        {
            Output.WriteError(exception.Message);
            return exception.ExitCode;
        }
        catch (Exception exception) when (exception is GitCommandException or ProcessNotFoundException)
        {
            Output.WriteError(exception.Message);
            return ExitCodes.ERROR_WRONG_INPUT;
        }
    }
}
