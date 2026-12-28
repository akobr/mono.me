using _42.Platform.Cli.Services.Processes;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services.Processes;

// The text of the command line; what a batch file makes of it is in RunCommandProcessTests, on Windows.
public class BatchCommandLineTests
{
    [Theory]
    [InlineData("run", "run")]
    [InlineData("--port=3", "\"--port=3\"")]
    [InlineData("C:\\app\\main.js", "C:\\app\\main.js")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("a&b", "\"a&b\"")]
    [InlineData("^", "\"^\"")]
    [InlineData("ä", "\"ä\"")]
    [InlineData("%PATH%", "\"%%cd:~,%PATH%%cd:~,%\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("a\\\"b", "\"a\\\\\"\"b\"")]
    [InlineData("C:\\dir\\", "\"C:\\dir\\\\\"")]
    [InlineData("\\\\server\\a b\\\\", "\"\\\\server\\a b\\\\\\\\\"")]
    public void AnArgument_IsQuotedForCmd(string argument, string written)
    {
        BatchCommandLine.Build(@"C:\node\npm.cmd", [argument]).ShouldBe($"/e:on /v:off /d /s /c \"\"C:\\node\\npm.cmd\" {written}\"");
    }

    [Fact]
    public void TheBatchFile_IsAlwaysQuoted()
    {
        BatchCommandLine.Build(@"C:\100% (x86)\npx.cmd", []).ShouldBe("/e:on /v:off /d /s /c \"\"C:\\100%%cd:~,% (x86)\\npx.cmd\"\"");
    }

    // Whatever an argument holds, cmd.exe is never outside the quotes when it reads it.
    [Theory]
    [InlineData("\"&calc")]
    [InlineData("\\\"&calc")]
    [InlineData("a\" & \"b")]
    [InlineData("\"\"\"&\"")]
    public void AnOperator_StandsBetweenQuotes(string argument)
    {
        var line = BatchCommandLine.Build("x.cmd", [argument]);
        var isQuoted = false;

        // Without the outer quotes, as cmd.exe strips them.
        foreach (var character in line[(line.IndexOf('"') + 1)..^1])
        {
            isQuoted ^= character == '"';
            (character == '&' && !isQuoted).ShouldBeFalse(line);
        }

        isQuoted.ShouldBeFalse(line);
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\r")]
    [InlineData("a\0b")]
    public void ALineBreak_CannotBeCarried(string argument)
    {
        BatchCommandLine.CanCarry(["a", argument]).ShouldBeFalse();
        BatchCommandLine.CanCarry(["a", "b\tc"]).ShouldBeTrue();
    }

    [Theory]
    [InlineData(@"C:\node\npm.cmd", true)]
    [InlineData(@"C:\tools\Build.BAT", true)]
    [InlineData(@"C:\node\node.exe", false)]
    [InlineData("/usr/bin/cmd", false)]
    public void ABatchFile_IsToldByItsExtension(string path, bool isBatchFile)
    {
        BatchCommandLine.IsBatchFile(path).ShouldBe(isBatchFile);
    }
}
