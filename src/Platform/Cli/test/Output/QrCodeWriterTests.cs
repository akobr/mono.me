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

    // Building the writer reads nothing of the terminal: McMaster builds sform account as the parent of every account command.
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

    private bool TryWrite(Uri? address = null)
    {
        var terminal = new QrCodeTerminal(
            () => _writesToConsole,
            () => _columns,
            () => _rows,
            () => _takesEscapeCodes,
            name => _environment.GetValueOrDefault(name));

        return new QrCodeWriter(_console.Object, Environment(), terminal).TryWrite(address ?? new Uri(Address), Caption);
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
