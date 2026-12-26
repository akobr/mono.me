using System.ComponentModel;
using System.Diagnostics;
using _42.Monorepo.Cli.Scripting;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Scripting;

/// <summary>
/// Runs scripts in the real shells of the machine; a shell that is not installed is skipped.
/// </summary>
public class ScriptShellTests
{
    // A native command that ends with the code 3, in the syntax of each shell.
    private static readonly string NativeFailure = OperatingSystem.IsWindows() ? "cmd /c 'exit 3'" : "sh -c 'exit 3'";
    private static readonly string NativeSuccess = OperatingSystem.IsWindows() ? "cmd /c 'exit 0'" : "sh -c 'exit 0'";

    public static TheoryData<string> PowerShells => OperatingSystem.IsWindows()
        ? new TheoryData<string>(ScriptShell.POWERSHELL, ScriptShell.PWSH)
        : new TheoryData<string>(ScriptShell.PWSH);

    public static TheoryData<string> PosixShells => new(ScriptShell.BASH, ScriptShell.SH);

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_ReturnsTheExitCodeOfTheScript(string shell)
    {
        (await RunAsync(shell, "echo 42")).ShouldBe((0, "42"));
        (await RunAsync(shell, "exit 7")).ExitCode.ShouldBe(7);
        (await RunAsync(shell, "exit 7 # the end")).ExitCode.ShouldBe(7);
        (await RunAsync(shell, NativeFailure)).ExitCode.ShouldBe(3);
        (await RunAsync(shell, NativeFailure + " # the end")).ExitCode.ShouldBe(3);
        (await RunAsync(shell, NativeFailure + "; echo after")).ShouldBe((3, "after"));
        (await RunAsync(shell, NativeSuccess)).ExitCode.ShouldBe(0);
        (await RunAsync(shell, NativeFailure + "; return; echo after")).ShouldBe((3, string.Empty));
        (await RunAsync(shell, $"1..3 | ForEach-Object {{ {NativeFailure}; echo $_; break }}")).ShouldBe((3, "1"));
        (await RunAsync(shell, NativeFailure + "\nif ($LASTEXITCODE -ne 0) { continue }")).ExitCode.ShouldBe(3);
        (await RunAsync(shell, "param([string] $Name = 'x')\necho $Name")).ShouldBe((0, "x"));
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_FailsForAFailedCmdlet(string shell)
    {
        (await RunAsync(shell, "Get-Item ./does-not-exist; echo after")).ShouldBe((1, string.Empty));
        (await RunAsync(shell, "throw 'no'")).ExitCode.ShouldBe(1);
        (await RunAsync(shell, "this-command-does-not-exist; echo after")).ShouldBe((1, string.Empty));
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_WritesATableAtTheEndOfAScript(string shell)
    {
        // It waits for more rows to find the width of the columns, and 'exit' would not write it any more.
        var (exitCode, output) = await RunAsync(shell, "[pscustomobject]@{ Name = 'x'; Size = 42 }");

        exitCode.ShouldBe(0);
        output.ShouldContain("42");
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_ReturnsTheExitCodeWhereAPolicyLimitsTheLanguage(string shell)
    {
        // As AppLocker does it for a whole session: no method can be called.
        const string limit = "$ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'\n";

        (await RunAsync(shell, limit + "echo 42")).ShouldBe((0, "42"));
        (await RunAsync(shell, limit + NativeFailure)).ExitCode.ShouldBe(3);
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_RunsAScriptWithUsingStatements(string shell)
    {
        // PowerShell allows them only at the start of a script. The rest has to work as without them.
        const string statement = "using namespace System.Text\n";

        (await RunAsync(shell, "# it's a comment\nUsing  Namespace System.Text; [StringBuilder]::new('it''s').ToString()")).ShouldBe((0, "it's"));
        (await RunAsync(shell, statement + "param([string] $Name = 'x')\necho $Name")).ShouldBe((0, "x"));

        // PowerShell takes the curly quotes for straight ones: the first text here is 'a', the second one has three letters.
        (await RunAsync(shell, statement + "(\u2018a\u2019 + \"\u2018b\u2019\").Length")).ShouldBe((0, "4"));
        (await RunAsync(shell, statement + "exit 7 # the end")).ExitCode.ShouldBe(7);
        (await RunAsync(shell, statement + "throw 'no'")).ExitCode.ShouldBe(1);
        (await RunAsync(shell, statement + "Get-Item ./does-not-exist; echo after")).ShouldBe((1, string.Empty));
        (await RunAsync(shell, statement + NativeFailure + "; return; echo after")).ShouldBe((3, string.Empty));
        (await RunAsync(shell, statement + $"1..3 | ForEach-Object {{ {NativeFailure}; echo $_; break }}")).ShouldBe((3, "1"));
        (await RunAsync(shell, statement + "[pscustomobject]@{ Name = 'x'; Size = 42 }")).Output.ShouldContain("42");
        (await RunAsync(shell, "echo 'it is using namespace X'")).ShouldBe((0, "it is using namespace X"));
    }

    [Theory]
    [InlineData("using namespace X", true)]
    [InlineData(" \r\n\tUSING `\n  module X", true)]
    [InlineData("#requires -Version 7\r# a comment\n\n<# one\n# more #> using assembly X", true)]
    [InlineData("Write-Output 'using namespace X'", false)]
    [InlineData("# using namespace X\necho 1", false)]
    [InlineData("<# a\nusing namespace X #>\necho 1", false)]
    [InlineData("<# using namespace X", false)]
    [InlineData("echo 1\nusing namespace X", false)]
    [InlineData("usingnamespace X", false)]
    public void PowerShell_CallsAMethodOnlyForAUsingStatement(string script, bool expected)
    {
        // Where a policy limits the language, the call would refuse a script that has only the words.
        ScriptShell.CreateStartInfo(ScriptShell.PWSH, script).ArgumentList[^1]
            .Contains("[scriptblock]::Create(", StringComparison.Ordinal).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public async Task PowerShell_KeepsQuotesAndLines(string shell)
    {
        var (exitCode, output) = await RunAsync(shell, "$name = \"a 'b' \"\"c\"\" C:\\d\\\"\necho \"$name\"\necho $(if (Test-Path .) { \"here\" } else { 'nowhere' })");

        exitCode.ShouldBe(0);
        output.ShouldBe("a 'b' \"c\" C:\\d\\\nhere");
    }

    [Theory]
    [MemberData(nameof(PosixShells))]
    public async Task PosixShells_StopAtTheFirstFailure(string shell)
    {
        // The 'bash' that Windows finds first is the one of WSL, which has no access to the environment of the process.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shells are tested on Linux and macOS.");

        (await RunAsync(shell, "echo \"4  2\"")).ShouldBe((0, "4  2"));
        (await RunAsync(shell, "exit 7")).ExitCode.ShouldBe(7);
        (await RunAsync(shell, "sh -c 'exit 3'; echo after")).ShouldBe((3, string.Empty));
        (await RunAsync(shell, "sh -c 'exit 3'\necho after")).ShouldBe((3, string.Empty));
    }

    [Fact]
    public async Task Bash_FailsForAFailureInsideOfAPipe()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shells are tested on Linux and macOS.");

        (await RunAsync(ScriptShell.BASH, "false | cat")).ExitCode.ShouldBe(1);
    }

    [Fact]
    public async Task Cmd_KeepsQuotesAndTheExitCode()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "cmd exists only on Windows.");

        (await RunAsync(ScriptShell.CMD, "echo \"4  2\"")).ShouldBe((0, "\"4  2\""));
        (await RunAsync(ScriptShell.CMD, "exit 7")).ExitCode.ShouldBe(7);
    }

    [Fact]
    public void Cmd_RefusesAScriptOfSeveralLines()
    {
        // It would run the first line, leave out the others and return 0.
        Should.Throw<NotSupportedException>(() => ScriptShell.CreateStartInfo(ScriptShell.CMD, "echo 1\necho 2"));
    }

    [Fact]
    public void GetShell_PrefersTheConfiguredShell()
    {
        ScriptShell.GetShell(" bash ").ShouldBe("bash");
        ScriptShell.GetShell(" ").ShouldBe(OperatingSystem.IsWindows() ? "powershell" : "pwsh");
        ScriptShell.GetShell(null).ShouldBe(OperatingSystem.IsWindows() ? "powershell" : "pwsh");
    }

    [Theory]
    [InlineData("pwsh", true)]
    [InlineData("/usr/bin/pwsh", true)]
    [InlineData("PowerShell.exe", true)]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", true)]
    [InlineData("C:/Program Files/Git/bin/bash.exe", false)]
    [InlineData("bash", false)]
    public void IsPowerShell_KnowsTheShellByItsFileName(string shell, bool expected)
    {
        ScriptShell.IsPowerShell(shell).ShouldBe(expected);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string shell, string script)
    {
        var startInfo = ScriptShell.CreateStartInfo(shell, script);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.RedirectStandardInput = true;

        Process? process = null;

        try
        {
            process = Process.Start(startInfo);
        }
        catch (Win32Exception)
        {
            Assert.Skip($"The shell '{shell}' is not installed.");
        }

        using (process)
        {
            process.ShouldNotBeNull();
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await error;
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            return (process.ExitCode, output.ReplaceLineEndings("\n").Trim());
        }
    }
}
