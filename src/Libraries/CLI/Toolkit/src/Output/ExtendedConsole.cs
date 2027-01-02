using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Alba.CsConsoleFormat;
using McMaster.Extensions.CommandLineUtils;
using Sharprompt;
using ShellProgressBar;

using Prompt = Sharprompt.Prompt;

namespace _42.CLI.Toolkit.Output;

/// <summary>
/// The console of a command-line tool. On a console, documents, lines and tables are rendered at its width, with colors.
/// When the standard output goes to a file, a pipe or a program, they are plain text: each row is a line of its own, without
/// colors and trailing spaces, as wide as the variable <c>COLUMNS</c> says, or 250 characters.
/// </summary>
public class ExtendedConsole : IExtendedConsole
{
    internal const int DEFAULT_WIDTH_WITHOUT_CONSOLE = 250;
    internal const int MIN_WIDTH_WITHOUT_CONSOLE = 20;

    private const string COLUMNS_VARIABLE = "COLUMNS";

    private readonly ITreeOutputBuilder _treeBuilder;
    private readonly Lazy<bool> _hasConsoleWidth;
    private readonly Lazy<int> _widthWithoutConsole;
    private ProgressBar? _activeProgressBar;

    public ExtendedConsole(IConsole console)
        : this(console, ReadConsoleWidth, Environment.GetEnvironmentVariable)
    {
    }

    // consoleWidth: the width of the console, null (or 0) when there is none.
    internal ExtendedConsole(IConsole console, Func<int?> consoleWidth, Func<string, string?> getVariable)
    {
        Console = console;
        _treeBuilder = new TreeOutputBuilder();
        _hasConsoleWidth = new Lazy<bool>(() => consoleWidth() is > 0);
        _widthWithoutConsole = new Lazy<int>(() => ReadColumns(getVariable));

        Theme = new ConsoleTheme
        {
            ForegroundColor = ConsoleColor.Gray,
            HeaderColor = ConsoleColor.White,
            HighlightColor = ConsoleColor.Magenta,
            LowlightColor = ConsoleColor.DarkGray,
            ErrorColor = ConsoleColor.Red,
        };
    }

    public IConsole Console { get; }

    public IConsoleTheme Theme { get; set; }

    public bool HasMainProgressBar => _activeProgressBar is not null;

    /// <summary>
    /// Gets a value indicating whether the standard output of the process goes to a console. When it does not, the output is
    /// plain text. A writer set with <see cref="System.Console.SetOut"/> does not count: on a console, documents are still
    /// rendered for the console, and a row as wide as the console is not ended in that writer.
    /// </summary>
    public bool WritesToConsole => !Console.IsOutputRedirected && _hasConsoleWidth.Value;

    public void Write(params object[] elements)
    {
        Document document = new();
        document.Children.Add(elements);
        Write(document);
    }

    public void WriteLine(params object[] elements)
    {
        if (elements.Length < 1)
        {
            Console.WriteLine();
            return;
        }

        Document document = new();
        document.Children.Add(elements);
        Write(document);
        Console.WriteLine();
    }

    public void WriteTree<T>(IComposition<T> root, Func<T, string> nodeRenderFunction)
    {
        Console.Write(_treeBuilder.BuildTree(root, nodeRenderFunction, 1));
    }

    public void WriteTree<T>(IComposition<T> root, Func<T, IConsoleOutput> nodeRenderFunction)
    {
        TreeOutputConsoleRenderer renderer = new(this);
        renderer.RenderTree(root, nodeRenderFunction, 1);
    }

    public void WriteTable<T>(
        IEnumerable<T> rows,
        Func<T, IEnumerable<Cell>> rowRenderFunction,
        IEnumerable<IHeaderColumn>? headers = null)
    {
        var grid = new Grid
        {
            Stroke = LineThickness.None,
            Color = Theme.ForegroundColor,
            Margin = new Thickness(1, 0),
        };

        var noHeaders = true;

        if (headers is not null)
        {
            var headerList = headers.ToList();

            if (headerList.Count > 0)
            {
                noHeaders = false;

                var headerCells = headerList
                    .Select(header => new Cell(header.Content) { Stroke = LineThickness.None, Margin = new Thickness(1, 0) })
                    .ToList();

                grid.Columns.Add(headerList
                    .Select(header => header.Size)
                    .OfType<object>()
                    .ToArray());

                grid.Children.Add(headerCells);
                grid.Children.Add(
                    new Cell(new Separator())
                    {
                        ColumnSpan = headerList.Count,
                        Stroke = LineThickness.None,
                    });
            }
        }

        var rowCells = Array.Empty<object>();

        foreach (var row in rows)
        {
            rowCells = rowRenderFunction(row)
                .OfType<object>()
                .ToArray();

            grid.Children.Add(rowCells);
        }

        if (noHeaders)
        {
            grid.Columns.Add(rowCells
                .Select(c => GridLength.Auto)
                .OfType<object>()
                .ToArray());
        }

        WriteExactDocument(new Document(grid));
        Console.WriteLine();
    }

    public void Write(Document document)
    {
        document.Color = Theme.ForegroundColor;

        // The padding, not the margin: Alba cuts the end of a wrapped row of a document with a margin.
        document.Padding = Thickness.Add(document.Padding, new Thickness(2, 0, 2, 0));
        Render(document);
    }

    public void WriteExactDocument(Document document)
    {
        Render(document);
    }

    public T Input<T>(InputOptions<T> options)
    {
        return Prompt.Input<T>(options);
    }

    public bool Confirm(ConfirmOptions options)
    {
        return Prompt.Confirm(options);
    }

    public string Password(PasswordOptions options)
    {
        return Prompt.Password(options);
    }

    public IEnumerable<T> List<T>(ListOptions<T> options)
    {
        return Prompt.List(options);
    }

    public T Select<T>(SelectOptions<T> options)
    {
        return Prompt.Select(options);
    }

    public IEnumerable<T> MultiSelect<T>(MultiSelectOptions<T> options)
    {
        return Prompt.MultiSelect(options);
    }

    public IProgressBar? GetMainProgressBar()
    {
        return _activeProgressBar;
    }

    public IProgressBar StartProgressBar(string message, ProgressBarOptions? options = null)
    {
        if (_activeProgressBar is not null)
        {
            return _activeProgressBar.Spawn(100, message, options);
        }

        return _activeProgressBar = new ProgressBar(100, message, options);
    }

    public void EndMainProgressBar()
    {
        _activeProgressBar?.Dispose();
        _activeProgressBar = null;
    }

    // COLUMNS when it is a number, at least MIN_WIDTH_WITHOUT_CONSOLE; else DEFAULT_WIDTH_WITHOUT_CONSOLE.
    internal static int ReadColumns(Func<string, string?> getVariable)
    {
        return int.TryParse(getVariable(COLUMNS_VARIABLE)?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var columns) && columns > 0
            ? Math.Max(columns, MIN_WIDTH_WITHOUT_CONSOLE)
            : DEFAULT_WIDTH_WITHOUT_CONSOLE;
    }

    private static int? ReadConsoleWidth()
    {
        try
        {
            return System.Console.BufferWidth;
        }
        catch (IOException)
        {
            // Windows: neither the standard output nor the standard error is a console.
            return null;
        }
    }

    // The renderer of Alba.CsConsoleFormat is for a console only. It takes the width from Console.BufferWidth, which throws
    // "The handle is invalid" on Windows when the standard output and error are both redirected, and can be 0 on Linux and
    // macOS without a terminal. And it does not end a row that is as wide as the console, because a console wraps it: in a
    // file all rows would be one line.
    private void Render(Document document)
    {
        if (WritesToConsole)
        {
            ConsoleRenderer.RenderDocument(document);
            return;
        }

        RenderPlainText(document);
    }

    // Each row of the document as a line without its trailing spaces. The last row is not ended: WriteLine and WriteTable end
    // it, and after a Write the text continues on the line.
    private void RenderPlainText(Document document)
    {
        using var target = new TextRenderTarget(new StringWriter(CultureInfo.InvariantCulture));
        var text = ConsoleRenderer.RenderDocumentToText(document, target, new Rect(0, 0, _widthWithoutConsole.Value, Size.Infinity));
        var lines = text.Split('\n').Select(line => line.TrimEnd()).ToList();

        // The text ends with a line break, which leaves an empty entry.
        if (lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        Console.Out.Write(string.Join(Console.Out.NewLine, lines));
    }
}
