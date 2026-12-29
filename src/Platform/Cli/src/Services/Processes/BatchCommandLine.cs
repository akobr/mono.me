using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace _42.Platform.Cli.Services.Processes;

// The command line that starts a batch file (.cmd, .bat) with cmd.exe, which reads its arguments by rules of its own:
// ProcessStartInfo.ArgumentList quotes for C programs, and there an & in an argument starts a second command.
// - An argument stands in double quotes unless it has only characters that mean nothing to cmd.exe; & | < > ^ ( ) and
//   spaces are plain text between the quotes.
// - A double quote is doubled, which leaves cmd.exe between quotes and which C programs read as one; the backslashes in
//   front of it, and those at the end of the argument, are doubled for C programs.
// - A % is followed by %cd:~,%, an expansion to nothing, whatever a variable CD holds, so that it starts no
//   name of a variable.
// - A line break ends the command line for cmd.exe, whatever stands around it, so an argument with one is refused.
internal static class BatchCommandLine
{
    private const string PlainPunctuation = "#$*+-./:?@\\_";

    // /e:on for the expansion above and /v:off for a plain ! whatever the registry says, /d without the AutoRun commands
    // of the registry, /s to strip exactly the outer quotes.
    private const string Switches = "/e:on /v:off /d /s /c";

    public static bool IsBatchFile(string path)
    {
        return path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CanCarry(IEnumerable<string> arguments)
    {
        return !arguments.Any(argument => argument.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0);
    }

    // The arguments of cmd.exe.
    public static string Build(string batchFile, IEnumerable<string> arguments)
    {
        var line = new StringBuilder(Switches).Append(" \"");
        AppendQuoted(line, batchFile);

        foreach (var argument in arguments)
        {
            line.Append(' ');

            if (IsPlain(argument))
            {
                line.Append(argument);
            }
            else
            {
                AppendQuoted(line, argument);
            }
        }

        return line.Append('"').ToString();
    }

    private static bool IsPlain(string argument)
    {
        return argument.Length > 0
            && argument[^1] != '\\'
            && argument.All(character => char.IsAsciiLetterOrDigit(character) || PlainPunctuation.Contains(character));
    }

    private static void AppendQuoted(StringBuilder line, string argument)
    {
        line.Append('"');
        var backslashes = 0;

        foreach (var character in argument)
        {
            switch (character)
            {
                case '\\':
                    backslashes++;
                    line.Append(character);
                    continue;
                case '"':
                    line.Append('\\', backslashes).Append("\"\"");
                    break;
                case '%':
                    line.Append("%%cd:~,%");
                    break;
                default:
                    line.Append(character);
                    break;
            }

            backslashes = 0;
        }

        line.Append('\\', backslashes).Append('"');
    }
}
