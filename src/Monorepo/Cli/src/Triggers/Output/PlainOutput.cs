using System.Linq;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Triggers.Ranges;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// Writes plain lines instead of rendered documents, which need a real console. Everything goes through <see cref="LogText"/>.
/// </summary>
public sealed class PlainOutput(IExtendedConsole console, IProcessEnvironment environment)
{
    public void WriteLine(string line = "")
    {
        console.Console.Out.WriteLine(LogText.CreateLine(line));
    }

    /// <summary>
    /// Writes an error, which GitHub Actions shows at the run and in the pull request.
    /// </summary>
    /// <param name="message">The message. Its other lines belong to the first one.</param>
    public void WriteError(string message)
    {
        WriteProblem("error", "Error", message);
    }

    /// <summary>
    /// Writes a warning in the same way as an error.
    /// </summary>
    /// <param name="message">The message. Its other lines belong to the first one.</param>
    public void WriteWarning(string message)
    {
        WriteProblem("warning", "Warning", message);
    }

    public void WriteAnnotation(string level, string message)
    {
        console.Console.Out.WriteLine(LogText.CreateAnnotation(level, message));
    }

    private void WriteProblem(string level, string label, string message)
    {
        if (GitHubActionsContextProvider.IsActive(environment))
        {
            WriteAnnotation(level, message);
            return;
        }

        var lines = message.ReplaceLineEndings("\n").Split('\n');
        console.Console.Error.WriteLine(LogText.CreateLine($"{label}: {lines[0]}"));

        foreach (var line in lines.Skip(1))
        {
            console.Console.Error.WriteLine(LogText.CreateLine($"  {line}"));
        }
    }
}
