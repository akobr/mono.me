using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.UnitTests.Commands;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Output;

// The QR code on the standard output: dark on light by escape codes or console colors, only in a console that shows it
// whole, with its caption, and nothing where it is turned off or cannot be scanned.
public class QrCodeWriterTests
{
    private const string Caption = "Scan this QR code:";

    // 41 columns and 21 lines; with the indent and a spare column, 44 columns and 23 lines.
    private const string Address = QrCodeTextTests.HostedAuthKitAddress;
    private const int CodeColumns = 41;
    private const int CodeLines = 21;

    private readonly RecordingConsole _console = new();
    private readonly Dictionary<string, string> _environment = new();
    private bool _writesToConsole = true;
    private int? _columns = 120;
    private int? _rows = 40;
    private bool _takesEscapeCodes = true;

    public QrCodeWriterTests()
    {
        _console.UseInnerConsole(redirectedInput: false);
    }

    [Fact]
    public void InAConsole_WritesTheCaptionThenTheCode_BlackOnWhite()
    {
        TryWrite().ShouldBeTrue();

        _console.Lines.ShouldBe([Caption]);
        _console.OutputAtLines.ShouldBe([0]);
        var written = OutputLines();
        written.Count.ShouldBe(CodeLines);
        written.ShouldAllBe(line => line.StartsWith(QrCodeWriter.INDENT + QrCodeWriter.BASIC_COLOR_ESCAPE, StringComparison.Ordinal)
            && line.EndsWith(QrCodeWriter.RESET_ESCAPE, StringComparison.Ordinal));
        QrCodeDecoder.Decode(QrCodeDecoder.LinesOf(_console.OutputText)).ShouldBe(Address);
    }

    [Theory]
    [InlineData(TerminalCapabilities.COLORTERM, "truecolor")]
    [InlineData(TerminalCapabilities.WT_SESSION, "9f4c")]
    public void InATerminalWith24BitColors_WritesExactBlackOnWhite(string variable, string value)
    {
        _environment[variable] = value;

        TryWrite().ShouldBeTrue();

        OutputLines().ShouldAllBe(line => line.StartsWith(QrCodeWriter.INDENT + QrCodeWriter.TRUE_COLOR_ESCAPE, StringComparison.Ordinal));
    }

    // A Windows console without virtual terminal processing: the console API's colors, set and reset for every line.
    [Fact]
    public void WithoutEscapeCodes_SetsTheConsoleColors_AndResetsThemOnEveryLine()
    {
        _takesEscapeCodes = false;

        TryWrite().ShouldBeTrue();

        _console.OutputText.ShouldNotContain("\u001b");
        _console.Inner!.VerifySet(console => console.ForegroundColor = ConsoleColor.Black, Times.Exactly(CodeLines));
        _console.Inner.VerifySet(console => console.BackgroundColor = ConsoleColor.White, Times.Exactly(CodeLines));
        _console.Inner.Verify(console => console.ResetColor(), Times.Exactly(CodeLines));
        QrCodeDecoder.Decode(QrCodeDecoder.LinesOf(_console.OutputText)).ShouldBe(Address);
    }

    // The address as the prompt prints it: ToString() would unescape %2B into a + (a space in a query) and %20.
    [Fact]
    public void TheCode_HoldsTheAbsoluteUri()
    {
        var address = new Uri("https://auth.example.com/device?user_code=BCDF-GHJK&q=%2B%20y");

        TryWrite(address).ShouldBeTrue();

        QrCodeDecoder.Decode(QrCodeDecoder.LinesOf(_console.OutputText)).ShouldBe(address.AbsoluteUri);
        address.AbsoluteUri.ShouldContain("%2B%20");
    }

    [Theory]
    [InlineData("never")]
    [InlineData("NEVER")]
    [InlineData(" never ")]
    public void TurnedOff_WritesNothing(string value)
    {
        _environment[SformVariables.QR_CODE] = value;

        TryWrite().ShouldBeFalse();

        ShouldHaveWrittenNothing();
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("always")]
    [InlineData("")]
    public void AutoOrAnotherValue_Draws(string value)
    {
        _environment[SformVariables.QR_CODE] = value;

        TryWrite().ShouldBeTrue();
    }

    // A file, a pipe or a log: no phone scans it.
    [Fact]
    public void OutputThatIsNoConsole_WritesNothing()
    {
        _writesToConsole = false;

        TryWrite().ShouldBeFalse();

        ShouldHaveWrittenNothing();
    }

    // The code needs its colors, and a terminal without them would show it in the theme's own.
    [Theory]
    [InlineData(SformVariables.NO_COLOR, "1")]
    [InlineData(TerminalCapabilities.TERM, "dumb")]
    [InlineData(TerminalCapabilities.TERM, " DUMB ")]
    public void WithoutColors_WritesNothing(string variable, string value)
    {
        _environment[variable] = value;

        TryWrite().ShouldBeFalse();

        ShouldHaveWrittenNothing();
    }

    [Fact]
    public void APayloadThatFitsNoVersion_WritesNothing()
    {
        TryWrite(new Uri("https://example.com/?q=" + new string('a', 3000))).ShouldBeFalse();

        ShouldHaveWrittenNothing();
    }

    // The width must leave the last column free; the height must hold the caption, the code and the line where sform waits.
    [Theory]
    [InlineData(null, 40)]
    [InlineData(2 + CodeColumns, 40)]
    [InlineData(80, 20)]
    [InlineData(80, CodeLines + 1)]
    public void ATerminalTooSmall_SaysSo_AndDrawsNothing(int? columns, int? rows)
    {
        _columns = columns;
        _rows = rows;

        TryWrite().ShouldBeFalse();

        _console.Lines.ShouldBe(["The terminal is too small for a QR code; it needs 44 columns and 23 lines."]);
        _console.OutputText.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2 + CodeColumns + 1, 40)]
    [InlineData(80, 24)]
    [InlineData(80, CodeLines + 2)]
    [InlineData(80, null)]
    public void ATerminalLargeEnough_Draws(int columns, int? rows)
    {
        _columns = columns;
        _rows = rows;

        TryWrite().ShouldBeTrue();

        OutputLines().Count.ShouldBe(CodeLines);
    }

    // The caption of the prompt names the user code, so it stays in view: the height counts its lines as the toolkit wraps
    // them. At 44 columns it takes three lines, at 80 two, so 80 × 24 holds it with the code and the line where sform waits.
    [Theory]
    [InlineData(2 + CodeColumns + 1, 24, "The terminal is too small for a QR code; it needs 44 columns and 25 lines.")]
    [InlineData(80, 23, "The terminal is too small for a QR code; it needs 44 columns and 24 lines.")]
    [InlineData(40, 40, "The terminal is too small for a QR code; it needs 44 columns and 25 lines.")]
    [InlineData(null, null, "The terminal is too small for a QR code; it needs 44 columns and 25 lines.")]
    public void ATerminalTooShortForTheWrappedCaption_SaysSo(int? columns, int? rows, string hint)
    {
        _columns = columns;
        _rows = rows;

        TryWrite(caption: PromptCaption()).ShouldBeFalse();

        _console.Lines.ShouldBe([hint]);
        _console.OutputText.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2 + CodeColumns + 1, 25)]
    [InlineData(80, 24)]
    [InlineData(120, 23)]
    public void ATerminalTallEnoughForTheWrappedCaption_Draws(int columns, int rows)
    {
        _columns = columns;
        _rows = rows;

        TryWrite(caption: PromptCaption()).ShouldBeTrue();

        OutputLines().Count.ShouldBe(CodeLines);
    }

    // Words on lines of the width less the margins of two columns each, as Alba wraps the toolkit's lines.
    [Theory]
    [InlineData(44, 3)]
    [InlineData(80, 2)]
    [InlineData(95, 1)]
    public void CaptionLines_AreTheWrappedLinesOfItsText(int width, int expected)
    {
        QrCodeWriter.CountCaptionLines(PromptCaption(), width).ShouldBe(expected);
    }

    // The count is the toolkit's own: its documents get a margin of two columns on each side, and Alba wraps them at the
    // width of the console. From 32 columns, the least width of any code (version 1, 29 columns with the quiet zone).
    [Fact]
    public void CaptionLines_AreTheLinesAlbaRendersTheCaptionInto()
    {
        var mismatches = new List<string>();

        for (var width = 32; width <= 130; width++)
        {
            var document = new Alba.CsConsoleFormat.Document { Margin = new Alba.CsConsoleFormat.Thickness(2, 0, 2, 0) };
            document.Children.Add(PromptCaption());
            var text = Alba.CsConsoleFormat.ConsoleRenderer.RenderDocumentToText(
                document,
                new Alba.CsConsoleFormat.TextRenderTarget(),
                new Alba.CsConsoleFormat.Rect(0, 0, width, Alba.CsConsoleFormat.Size.Infinity));
            var rendered = text.Split('\n').Count(line => line.Trim().Length > 0);
            var counted = QrCodeWriter.CountCaptionLines(PromptCaption(), width);

            if (counted != rendered)
            {
                mismatches.Add($"{width} columns: {counted} lines counted, {rendered} rendered:\n{text}");
            }
        }

        mismatches.ShouldBeEmpty(string.Join("\n", mismatches));
    }

    [Theory]
    [InlineData("", 44, 1)]
    [InlineData("a", 5, 1)]
    [InlineData("a b", 5, 2)]
    [InlineData("abcdefghij", 8, 3)]
    [InlineData("  spaced   words  ", 80, 1)]
    public void CaptionLines_OfEdgeCases(string text, int width, int expected)
    {
        QrCodeWriter.CountCaptionLines([text], width).ShouldBe(expected);
    }

    // Building the writer reads nothing of the terminal: McMaster builds sform account as the parent of every account command.
    // A strict console without setups throws on any read, so the public constructor of Startup reads nothing either.
    [Fact]
    public void Building_WithTheConsoleOfStartup_ReadsNothingOfIt()
    {
        var console = new Mock<_42.CLI.Toolkit.Output.IExtendedConsole>(MockBehavior.Strict);

        _ = new QrCodeWriter(console.Object, Environment());

        console.Invocations.ShouldBeEmpty();
    }

    [Fact]
    public void Building_ReadsNoTerminal()
    {
        var reads = 0;
        _ = new QrCodeWriter(
            _console.Object,
            Environment(),
            new QrCodeTerminal(() => ++reads > 0, () => ++reads, () => ++reads, () => ++reads > 0, name => (++reads).ToString()));

        reads.ShouldBe(0);
    }

    // The caption of the prompt with a complete address, with the user code highlighted.
    private object[] PromptCaption()
    {
        return
        [
            "Or scan this QR code with your phone to open the page with the code ",
            new Alba.CsConsoleFormat.Span("RRGQ-BJVS"),
            " filled in:",
        ];
    }

    private bool TryWrite(Uri? address = null, object[]? caption = null)
    {
        var terminal = new QrCodeTerminal(
            () => _writesToConsole,
            () => _columns,
            () => _rows,
            () => _takesEscapeCodes,
            name => _environment.GetValueOrDefault(name));

        return new QrCodeWriter(_console.Object, Environment(), terminal).TryWrite(address ?? new Uri(Address), caption ?? [Caption]);
    }

    private SformEnvironment Environment()
    {
        var paths = CliPaths.Create(new MockFileSystem(), null, MockUnixSupport.Path(@"C:\tools\sform"), () => MockUnixSupport.Path(@"C:\Users\ada"));
        return SformEnvironment.FromEnvironment(name => _environment.GetValueOrDefault(name), paths);
    }

    private List<string> OutputLines()
    {
        return _console.OutputText.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();
    }

    private void ShouldHaveWrittenNothing()
    {
        _console.Lines.ShouldBeEmpty();
        _console.OutputText.ShouldBeEmpty();
    }
}
