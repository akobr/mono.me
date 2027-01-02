using System;
using System.Collections.Generic;
using System.Linq;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Configuration;
using Alba.CsConsoleFormat;
using Net.Codecrete.QrCodeGenerator;

namespace _42.Platform.Cli.Output;

// The QR code of an address on the standard output, dark on light whatever the theme of the terminal: a scanner needs
// dark modules on a light ground, and the theme's own colors would invert the code on a dark theme. The caption goes
// through the toolkit; the code goes to the inner console as it is (Alba would lay it out), in UTF-8 for the half blocks.
// It is drawn only where a phone can scan it: a console (ExtendedConsole.WritesToConsole), with colors (no NO_COLOR, no
// TERM=dumb), wide and tall enough, unless SFORM_QR_CODE=never.
public sealed class QrCodeWriter : IQrCodeWriter
{
    // The margin of the toolkit's lines, so the code stands under its caption.
    internal const string INDENT = "  ";

    // Black on white: 24-bit where the terminal has it, else the basic colors (30, 47), which every terminal knows.
    internal const string TRUE_COLOR_ESCAPE = "\u001b[38;2;0;0;0m\u001b[48;2;255;255;255m";
    internal const string BASIC_COLOR_ESCAPE = "\u001b[30;47m";
    internal const string RESET_ESCAPE = "\u001b[0m";

    private readonly IExtendedConsole _console;
    private readonly SformEnvironment _environment;
    private readonly QrCodeTerminal _terminal;

    public QrCodeWriter(IExtendedConsole console, SformEnvironment environment)
        : this(console, environment, QrCodeTerminal.Of(console))
    {
    }

    internal QrCodeWriter(IExtendedConsole console, SformEnvironment environment, QrCodeTerminal terminal)
    {
        _console = console;
        _environment = environment;
        _terminal = terminal;
    }

    public bool TryWrite(Uri address, params object[] caption)
    {
        if (_environment.IsQrCodeOff
            || !_terminal.WritesToConsole()
            || TerminalCapabilities.IsNoColor(_terminal.GetVariable)
            || TerminalCapabilities.IsDumb(_terminal.GetVariable))
        {
            return false;
        }

        IReadOnlyList<string> lines;

        try
        {
            // The address as the prompt prints it: ToString() would unescape %2B and %20 into another address.
            lines = QrCodeText.Render(address.AbsoluteUri);
        }
        catch (DataTooLongException)
        {
            return false;
        }

        // A spare column: in the Windows console host a line that fills the last column moves the cursor down by itself,
        // and the line end would leave an empty row inside the code. The caption (which names the user code) and the line
        // where sform waits stay in view with the code, so the height counts the caption's lines as the toolkit wraps them
        // at this width; a window of unknown height scrolls back. The toolkit wraps at the buffer's width, which is the
        // window's in the terminals of today, and a wider buffer only takes fewer lines. The hint names a size that always
        // holds the code: the least width, and the height there, where the caption takes the most lines.
        var columns = INDENT.Length + lines[0].Length + 1;
        var width = _terminal.Columns();

        if (width is not { } known
            || known < columns
            || (_terminal.Rows() is { } height && height < CountCaptionLines(caption, known) + lines.Count + 1))
        {
            var rows = CountCaptionLines(caption, columns) + lines.Count + 1;
            _console.WriteLine($"The terminal is too small for a QR code; it needs {columns} columns and {rows} lines.".ThemedLowlight(_console.Theme));
            return false;
        }

        _console.WriteLine(caption);
        WriteCode(lines);
        return true;
    }

    // The lines the toolkit wraps the caption into in a window of the width: words on lines of the width less its margin of
    // two columns on each side, and a word longer than a line broken across lines.
    internal static int CountCaptionLines(object[] caption, int width)
    {
        var room = Math.Max(1, width - (2 * INDENT.Length));
        var text = string.Concat(caption.Select(element => element switch
        {
            Span span => span.Text,
            _ => element?.ToString(),
        }));
        var count = 1;
        var used = 0;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (used == 0)
            {
                used = word.Length;
            }
            else if (used + 1 + word.Length <= room)
            {
                used += 1 + word.Length;
            }
            else
            {
                count++;
                used = word.Length;
            }

            while (used > room)
            {
                count++;
                used -= room;
            }
        }

        return count;
    }

    private void WriteCode(IReadOnlyList<string> lines)
    {
        using var utf8 = _console.UseUtf8Output();
        var target = _console.Console;

        if (_terminal.TakesEscapeCodes())
        {
            // Escape codes depend neither on terminfo nor on how .NET reads NO_COLOR on Linux and macOS.
            var colors = TerminalCapabilities.SupportsTrueColor(_terminal.GetVariable) ? TRUE_COLOR_ESCAPE : BASIC_COLOR_ESCAPE;

            foreach (var line in lines)
            {
                // The reset comes before the line end, so a scroll does not paint the next line white.
                target.Out.Write(INDENT + colors + line + RESET_ESCAPE);
                target.Out.WriteLine();
            }
        }
        else
        {
            // A Windows console without virtual terminal processing: the console API sets the colors.
            foreach (var line in lines)
            {
                target.Out.Write(INDENT);
                target.ForegroundColor = ConsoleColor.Black;
                target.BackgroundColor = ConsoleColor.White;
                target.Out.Write(line);
                target.ResetColor();
                target.Out.WriteLine();
            }
        }

        target.Out.Flush();
    }
}
