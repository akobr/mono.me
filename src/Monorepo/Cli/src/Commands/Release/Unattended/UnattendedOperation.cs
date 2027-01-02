using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers.Output;
using LibGit2Sharp;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The base of what runs without questions: every end has a message and an exit code, also Ctrl+C and the end by a signal.
/// </summary>
public abstract class UnattendedOperation(PlainOutput output, IHostApplicationLifetime lifetime)
{
    private static readonly TimeSpan _maxTimeToStop = TimeSpan.FromSeconds(10);

    protected PlainOutput Output { get; } = output;

    protected async Task<int> RunAsync(Func<Task> operation)
    {
        // Too early for anything to change, and for the handler below, which would wait for a command that has not started.
        if (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            return Stop();
        }

        using var isDone = new ManualResetEventSlim();

        // The host knows only Ctrl+C. The others would end this process at once, and a push would go on without it.
        using var termination = StopOn(PosixSignal.SIGTERM);
        using var hangup = StopOn(PosixSignal.SIGHUP);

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

    /// <summary>
    /// Creates a tag that is on the remote already. It can be too late for it, and that is no failure of the command.
    /// </summary>
    protected void CreateLocalTag(IRepository repository, string tag, Commit commit)
    {
        try
        {
            repository.Tags.Add(tag, commit);
        }
        catch (NameConflictException) when (repository.Tags[tag]?.PeeledTarget.Sha == commit.Sha)
        {
            // Somebody else got it from the remote in the meantime, such as an editor with its 'git fetch'.
        }
        catch (LibGit2SharpException exception)
        {
            // With '--force', because it can also be at another commit by now.
            Output.WriteLine($"The tag could not be created in this clone. Run 'git tag --force {tag} {commit.Sha[..7]}'.");
            ShowDetails(exception.Message);
        }
    }

    protected void ShowDetails(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            Output.WriteLine($"  {line}");
        }
    }

    private PosixSignalRegistration StopOn(PosixSignal signal)
    {
        return PosixSignalRegistration.Create(signal, context =>
        {
            context.Cancel = true;
            lifetime.StopApplication();
        });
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
            return Stop();
        }
    }

    private int Stop()
    {
        Output.WriteError("Stopped. Nothing has changed.");
        return ExitCodes.WARNING_ABORTED;
    }
}
