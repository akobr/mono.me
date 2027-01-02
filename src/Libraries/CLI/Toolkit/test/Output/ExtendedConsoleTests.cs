using System.Globalization;
using _42.CLI.Toolkit.Output;
using McMaster.Extensions.CommandLineUtils;
using Moq;
using Shouldly;
using Xunit;

namespace _42.CLI.Toolkit.UnitTests.Output;

// An output that does not go to a console (a file, a pipe, a program that captures it) is plain text at a fixed width; each
// row is a line without trailing spaces.
public class ExtendedConsoleTests
{
    private const string LongAddress = "https://auth.example.com/device?user_code=BCDF-GHJK&client_id=client_01JAAAAAAAAAAAAAAAAAAAAAAA&state=0123456789";

    private readonly StringWriter _out = new();
    private readonly Dictionary<string, string> _environment = new();

    // Without a width (Windows with the output and the error redirected) and with the one of the terminal that the output
    // is redirected from.
    public static TheoryData<int?> ConsoleWidths => new((int?)null, 0, 40, 120);

    [Theory]
    [MemberData(nameof(ConsoleWidths))]
    public void WriteLine_IsPlainText_WithItsMargin(int? consoleWidth)
    {
        var console = Create(consoleWidth);

        console.WriteLine("To sign in, open ", "https://auth.example.com/device".ThemedHighlight(console.Theme), " and enter the code ", "BCDF-GHJK".ThemedHighlight(console.Theme), ".");

        _out.ToString().ShouldBe("  To sign in, open https://auth.example.com/device and enter the code BCDF-GHJK." + Environment.NewLine);
    }

    [Theory]
    [MemberData(nameof(ConsoleWidths))]
    public void HeaderAndImportantLines_EndWithOneLineBreak(int? consoleWidth)
    {
        var console = Create(consoleWidth);

        console.WriteHeader("Machine sign-in");
        console.WriteImportant("No default project is set.");
        console.WriteLine();

        Lines().ShouldBe(["# Machine sign-in", "! No default project is set.", string.Empty]);
    }

    // Every row used to be joined to the one before it when the document was as wide as the terminal.
    [Theory]
    [MemberData(nameof(ConsoleWidths))]
    public void Table_HasALineForEachRow(int? consoleWidth)
    {
        Create(consoleWidth).WriteTable(
            [new[] { "org1.proj1", "Owner" }, new[] { "org1.proj2", "Reader" }],
            row => row,
            headers: new[] { "Access point", "Role" });

        var lines = Lines();
        lines.Count.ShouldBe(4);
        lines[0].ShouldMatch(@"^ +Access point +Role$");
        lines[1].Trim().ShouldNotBeEmpty();
        lines[2].ShouldMatch(@"^ +org1\.proj1 +Owner$");
        lines[3].ShouldMatch(@"^ +org1\.proj2 +Reader$");
    }

    [Fact]
    public void Table_WithoutHeaders_HasALineForEachRow()
    {
        Create().WriteTable(
            [new[] { "org1.proj1", "Owner" }, new[] { "org1.proj2", "Reader" }],
            row => row,
            headers: (IEnumerable<string>?)null);

        var lines = Lines();
        lines.Count.ShouldBe(2);
        lines[0].ShouldMatch(@"^ +org1\.proj1 *Owner$");
        lines[1].ShouldMatch(@"^ +org1\.proj2 *Reader$");
    }

    // The default width keeps an address on its line.
    [Fact]
    public void ALongLine_IsNotWrappedAtTheDefaultWidth()
    {
        Create().WriteLine("Or open ", LongAddress, " with the code filled in.");

        Lines().ShouldBe([$"  Or open {LongAddress} with the code filled in."]);
    }

    [Fact]
    public void Columns_SetTheWidth_AndNoLineHasTrailingSpaces()
    {
        _environment["COLUMNS"] = "40";

        Create().WriteLine("The code expires in 10 minute(s). Open the address in a browser and enter the code there.");

        var lines = Lines();
        lines.Count.ShouldBeGreaterThan(2);
        lines.ShouldAllBe(line => line.Length <= 40 && line == line.TrimEnd());
        string.Join(" ", lines.Select(line => line.Trim())).ShouldBe("The code expires in 10 minute(s). Open the address in a browser and enter the code there.");
    }

    // Alba cut up to two characters from the end of a wrapped row, at some widths only.
    [Theory]
    [InlineData("The code expires in 10 minute(s). Open the address in a browser and enter the code there, or open the address with the code filled in.")]
    [InlineData(LongAddress + LongAddress + LongAddress)]
    public void AWrappedLine_KeepsEachCharacter_AtEveryWidth(string text)
    {
        for (var width = 20; width <= 300; width++)
        {
            var columns = width.ToString(CultureInfo.InvariantCulture);
            _environment["COLUMNS"] = columns;
            _out.GetStringBuilder().Clear();

            Create().WriteLine(text);

            Lines().ShouldAllBe(line => line.StartsWith("  ") && line.Length <= width - 2, columns);
            string.Concat(_out.ToString().Where(character => !char.IsWhiteSpace(character)))
                .ShouldBe(text.Replace(" ", string.Empty), $"COLUMNS={columns}");
        }
    }

    [Fact]
    public void Write_ContinuesTheLine()
    {
        var console = Create();

        console.Write("Your account is not registered, call ", "sform account register".ThemedHighlight(console.Theme));
        console.WriteLine();

        Lines().ShouldBe(["  Your account is not registered, call sform account register"]);
    }

    // A tool that sends its output elsewhere (System.Console.SetOut) after the console was made.
    [Fact]
    public void TheText_GoesToTheOutputOfTheMoment()
    {
        var later = new StringWriter();
        var current = _out;
        var inner = new Mock<IConsole>();
        inner.SetupGet(c => c.IsOutputRedirected).Returns(true);
        inner.SetupGet(c => c.Out).Returns(() => current);
        var console = new ExtendedConsole(inner.Object, () => null, _ => null);

        console.Write("first");
        current = later;
        console.Write("second");

        _out.ToString().ShouldBe("  first");
        later.ToString().ShouldBe("  second");
    }

    [Theory]
    [InlineData(null, 250)]
    [InlineData("100", 100)]
    [InlineData(" 80 ", 80)]
    [InlineData("5", 20)]
    [InlineData("0", 250)]
    [InlineData("-3", 250)]
    [InlineData("wide", 250)]
    public void Columns_AreReadAsAWidth(string? columns, int expected)
    {
        ExtendedConsole.ReadColumns(name => name == "COLUMNS" ? columns : null).ShouldBe(expected);
    }

    [Theory]
    [InlineData(false, 120, true)]
    [InlineData(false, 0, false)]
    [InlineData(false, null, false)]
    [InlineData(true, 120, false)]
    [InlineData(true, 0, false)]
    [InlineData(true, null, false)]
    public void WritesToConsole_NeedsAConsoleWidth_AndAnOutputThatIsNotRedirected(bool outputRedirected, int? width, bool expected)
    {
        var inner = Mock.Of<IConsole>(console => console.IsOutputRedirected == outputRedirected);

        new ExtendedConsole(inner, () => width, _ => null).WritesToConsole.ShouldBe(expected);
    }

    private ExtendedConsole Create(int? consoleWidth = null)
    {
        var console = new Mock<IConsole>();
        console.SetupGet(c => c.Out).Returns(_out);
        console.SetupGet(c => c.Error).Returns(TextWriter.Null);
        console.SetupGet(c => c.IsOutputRedirected).Returns(true);
        return new ExtendedConsole(console.Object, () => consoleWidth, name => _environment.GetValueOrDefault(name));
    }

    // The text before the last line break, split into lines.
    private List<string> Lines()
    {
        var text = _out.ToString();
        text.ShouldEndWith(Environment.NewLine);
        return text[..^Environment.NewLine.Length].Split(Environment.NewLine).ToList();
    }
}
