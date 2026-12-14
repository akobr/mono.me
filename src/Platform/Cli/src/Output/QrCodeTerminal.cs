using System;
using System.IO;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Services.Projects;

namespace _42.Platform.Cli.Output;

// The terminal as the QR code of a sign-in needs it: whether the standard output goes to a console (never a file or a
// pipe), the size of its window (null when unknown), whether it takes escape codes, and the variables of the run (NO_COLOR,
// TERM, COLORTERM, WT_SESSION). Each is read only when a code is about to be drawn, never when the writer is built.
internal sealed record QrCodeTerminal(
    Func<bool> WritesToConsole,
    Func<int?> Columns,
    Func<int?> Rows,
    Func<bool> TakesEscapeCodes,
    Func<string, string?> GetVariable)
{
    public static QrCodeTerminal Of(IExtendedConsole console)
    {
        var output = OutputTerminal.Of(console);
        return new QrCodeTerminal(
            output.HasConsole,
            () => ReadSize(() => System.Console.WindowWidth),
            () => ReadSize(() => System.Console.WindowHeight),
            output.TakesEscapeCodes,
            Environment.GetEnvironmentVariable);
    }

    // A size of the window when it is positive; null when it is 0 (a pseudo terminal without a size) or cannot be read.
    private static int? ReadSize(Func<int> read)
    {
        try
        {
            return read() is var size and > 0 ? size : null;
        }
        catch (IOException)
        {
            // Windows: no standard handle is a console.
            return null;
        }
    }
}
