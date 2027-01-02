using System.Diagnostics;
using System.Text;
using Shouldly;
using Xunit;

namespace _42.CLI.Toolkit.UnitTests;

// The built Toolkit.Example with an output that goes to a program or a file. A unit test cannot show these failures: they
// come from the console handles of a real process.
public sealed class RedirectedOutputTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"toolkit-example-{Guid.NewGuid():N}.txt");

    // How a program or a CI step runs a tool. On Windows the process has no console then, and every rendered line used to
    // end it with "The handle is invalid".
    [Fact]
    public async Task TextCapturedByAProgram_IsPlainLines()
    {
        var (exitCode, output) = await RunCapturedAsync("basic");

        exitCode.ShouldBe(0, output);
        ShouldBeTheTexts(output);
    }

    [Fact]
    public async Task ATableCapturedByAProgram_HasALineForEachRow()
    {
        var (exitCode, output) = await RunCapturedAsync("table");

        exitCode.ShouldBe(0, output);
        ShouldBeTheTable(output);
    }

    // From a terminal into a file: "tool > file", where the rows used to be one line, and "tool > file 2>&1" ("*> file" in
    // PowerShell), which used to end with "The handle is invalid".
    [Theory]
    [InlineData("")]
    [InlineData(" 2>&1")]
    public async Task TextWrittenToAFile_FromAWindowsConsole_IsPlainLines(string errorRedirection)
    {
        var (exitCode, output) = await RunInWindowsConsoleAsync("basic", errorRedirection);

        exitCode.ShouldBe(0, output);
        ShouldBeTheTexts(output);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" 2>&1")]
    public async Task ATableWrittenToAFile_FromAWindowsConsole_HasALineForEachRow(string errorRedirection)
    {
        var (exitCode, output) = await RunInWindowsConsoleAsync("table", errorRedirection);

        exitCode.ShouldBe(0, output);
        ShouldBeTheTable(output);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    private static void ShouldBeTheTexts(string output)
    {
        var lines = Lines(output);
        lines[0].ShouldBe("# This is a header");
        lines[1].ShouldStartWith("  A text content, a paragraph. ");
        lines.ShouldContain("! The important line.");
        lines[^1].ShouldBe("  Formatted text, where something can be more or less important.");
        lines.ShouldAllBe(line => line == line.TrimEnd());
    }

    // Number, name and GUID: a row that is joined to another one, or padded, does not match.
    private static void ShouldBeTheTable(string output)
    {
        var lines = Lines(output);
        lines[0].ShouldMatch("^ +Number +Name +GUID$");
        lines.Count(line => line.Contains("ExampleBasicCommand", StringComparison.Ordinal)).ShouldBe(1, output);
        lines.Skip(2).ShouldNotBeEmpty();

        foreach (var row in lines.Skip(2))
        {
            row.ShouldMatch("^ +[0-9]+ +[A-Za-z]+ +[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$");
        }
    }

    private static List<string> Lines(string output)
    {
        output.ShouldEndWith(Environment.NewLine);
        return output[..^Environment.NewLine.Length].Split(Environment.NewLine).ToList();
    }

    private static async Task<(int ExitCode, string Output)> RunCapturedAsync(string example)
    {
        var startInfo = CreateStartInfo(DotnetHost());
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.ArgumentList.Add(ExamplePath());
        startInfo.ArgumentList.Add("example");
        startInfo.ArgumentList.Add(example);

        using var process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await WaitForExitAsync(process);
        return (process.ExitCode, await output + await error);
    }

    // cmd.exe gets a console of its own, without a window, which the example inherits as in a terminal; only cmd.exe
    // redirects.
    private async Task<(int ExitCode, string Output)> RunInWindowsConsoleAsync(string example, string errorRedirection)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The console of a process is a matter of Windows; on Linux and macOS there is none to inherit here.");

        var startInfo = CreateStartInfo("cmd.exe");
        startInfo.Arguments = $"/d /s /c \"\"{DotnetHost()}\" \"{ExamplePath()}\" example {example} > \"{_file}\"{errorRedirection}\"";

        using var process = Process.Start(startInfo)!;
        await WaitForExitAsync(process);
        return (process.ExitCode, await File.ReadAllTextAsync(_file, TestContext.Current.CancellationToken));
    }

    private static ProcessStartInfo CreateStartInfo(string fileName)
    {
        var startInfo = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };

        // The width of the plain text is the default one, wherever the tests run.
        startInfo.Environment.Remove("COLUMNS");
        return startInfo;
    }

    private static async Task WaitForExitAsync(Process process)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string ExamplePath()
    {
        return Path.Combine(AppContext.BaseDirectory, "42.CLI.Toolkit.Example.dll");
    }

    // The dotnet host that runs the tests, else the one on the PATH.
    private static string DotnetHost()
    {
        var current = Environment.ProcessPath;

        if (current is not null && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } hostPath ? hostPath : "dotnet";
    }
}
