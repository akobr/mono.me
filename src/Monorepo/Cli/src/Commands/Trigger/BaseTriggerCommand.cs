using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Ranges;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Monorepo.Cli.Commands.Trigger;

/// <summary>
/// The base of the commands for triggers. They write plain lines instead of rendered documents, which have a margin and are
/// wrapped, and everything they show goes through <see cref="LogText"/>.
/// </summary>
public abstract class BaseTriggerCommand : BaseCommand
{
    protected BaseTriggerCommand(
        IExtendedConsole console,
        ICommandContext context,
        IProcessEnvironment processEnvironment,
        IFileSystem fileSystem)
        : base(console, context)
    {
        ProcessEnvironment = processEnvironment;
        FileSystem = fileSystem;
    }

    protected IProcessEnvironment ProcessEnvironment { get; }

    protected IFileSystem FileSystem { get; }

    protected override async Task<int> ExecuteAsync()
    {
        try
        {
            return await ExecuteTriggerAsync();
        }
        catch (TriggerException exception)
        {
            WriteErrors(exception.Messages);
            return ExitCodes.ERROR_WRONG_INPUT;
        }
    }

    protected abstract Task<int> ExecuteTriggerAsync();

    protected void WriteLine(string line)
    {
        Console.Console.Out.WriteLine(LogText.CreateLine(line));
    }

    protected void WriteErrors(IEnumerable<string> messages)
    {
        var isGitHub = GitHubActionsContextProvider.IsActive(ProcessEnvironment);

        foreach (var message in messages)
        {
            if (isGitHub)
            {
                WriteAnnotation("error", message);
                continue;
            }

            Console.Console.Error.WriteLine(LogText.CreateLine($"Error: {message}"));
        }
    }

    protected void WriteAnnotation(string level, string message)
    {
        Console.Console.Out.WriteLine(LogText.CreateAnnotation(level, message));
    }

    /// <summary>
    /// Writes a file and creates its folder; without a path nothing.
    /// </summary>
    protected void WriteFile(string? path, string content)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var fullPath = FileSystem.Path.GetFullPath(path);

            // The root of a drive has none.
            if (FileSystem.Path.GetDirectoryName(fullPath) is { Length: > 0 } folder)
            {
                FileSystem.Directory.CreateDirectory(folder);
            }

            FileSystem.File.WriteAllText(fullPath, content);
        }
        catch (System.Exception exception) when (exception is IOException or System.UnauthorizedAccessException)
        {
            throw new TriggerException($"'{path}' cannot be written: {exception.Message}");
        }
    }
}
