using System;
using System.Threading;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers.Output;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The base of what runs without questions: every end has a message and an exit code, also Ctrl+C.
/// </summary>
public abstract class UnattendedOperation(PlainOutput output, IHostApplicationLifetime lifetime)
{
    private static readonly TimeSpan _maxTimeToStop = TimeSpan.FromSeconds(10);

    protected PlainOutput Output { get; } = output;

    protected async Task<int> RunAsync(Func<Task> operation)
    {
        using var isDone = new ManualResetEventSlim();

        // After Ctrl+C the host would end the process without waiting for the message, and with the exit code 0.
        await using var registration = lifetime.ApplicationStopping.Register(() => isDone.Wait(_maxTimeToStop));

        try
        {
            return await RunToItsEndAsync(operation);
        }
        finally
        {
            isDone.Set();
        }
    }

    private async Task<int> RunToItsEndAsync(Func<Task> operation)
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
        catch (OperationCanceledException)
        {
            // Every step that could have changed something says it by itself.
            Output.WriteError("Stopped. Nothing has changed.");
            return ExitCodes.WARNING_ABORTED;
        }
    }
}
