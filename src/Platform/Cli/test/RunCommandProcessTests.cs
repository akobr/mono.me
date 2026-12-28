using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests;

// What the command of sform run gets, and what the streams, the exit code and the disk hold. The rules of the variables are
// in RunCommandTests, the starts that sform refuses in RunCommandRefusalProcessTests.
public sealed class RunCommandProcessTests : RunCommandProcessTestBase
{
    [Fact]
    public async Task TheCommand_GetsTheValues_ItsArguments_AndTheInput_AndGivesItsExitCode()
    {
        Resolve(new JsonObject { ["db"] = new JsonObject { ["host"] = "db.local", ["password"] = Secret, ["port"] = 5432, ["tls"] = true }, ["note"] = "two\nlines" });

        var result = await RunAsync(
            ["run", Key, "--", Probe, "--env", "DB__HOST", "--env", "DB__PASSWORD", "--env", "DB__PORT", "--env", "DB__TLS", "--env", "NOTE", "--input", "--exit", "17", "--error", "from the command", "--", "--prefix", "a b", "-v", string.Empty, "$HOME", "\"q\"\\"],
            input: "typed");

        result.ExitCode.ShouldBe(17, result.ToString());
        var printed = Printed(result);
        printed["arguments"]!.AsArray().Select(argument => argument!.GetValue<string>()).ShouldBe(["--prefix", "a b", "-v", string.Empty, "$HOME", "\"q\"\\"]);
        printed["input"]!.GetValue<string>().ShouldBe("typed");
        Variables(printed).ShouldBe(new Dictionary<string, string?>
        {
            ["DB__HOST"] = "db.local",
            ["DB__PASSWORD"] = Secret,
            ["DB__PORT"] = "5432",
            ["DB__TLS"] = "true",
            ["NOTE"] = "two\nlines",
        });
        result.Error.Trim().ShouldBe("from the command");
        Api.Requests.ShouldContain(ResolvedPath);
        Api.Requests.ShouldNotContain(EffectivePath);
        ShouldKeepNoValue();
    }

    [Fact]
    public async Task ASetVariable_IsKept_AndNamed_WithoutAValue()
    {
        Resolve(new JsonObject { ["port"] = 3000, ["mode"] = Secret, ["same"] = "1" });
        var variables = new Dictionary<string, string> { ["PORT"] = "4000", ["SAME"] = "1" };

        var kept = await RunAsync(["run", Key, "--", Probe, "--env", "PORT", "--env", "MODE"], variables);
        var replaced = await RunAsync(["run", Key, "--override", "--", Probe, "--env", "PORT"], variables);

        kept.ExitCode.ShouldBe(0, kept.ToString());
        Variables(Printed(kept)).ShouldBe(new Dictionary<string, string?> { ["PORT"] = "4000", ["MODE"] = Secret });
        kept.Error.Trim().ShouldBe("Set already, and kept instead of the configuration (--override replaces them): PORT ($.port).");
        Variables(Printed(replaced)).ShouldBe(new Dictionary<string, string?> { ["PORT"] = "3000" });
        replaced.Error.ShouldBeEmpty();
    }

    // npm, npx, pnpm and vite are batch files on Windows, which cmd.exe starts by rules of its own.
    [Fact]
    public async Task ABatchFile_GetsItsArgumentsAsTheyAre()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files are those of Windows.");
        }

        Resolve(new JsonObject { ["db"] = new JsonObject { ["password"] = Secret } });
        var folder = Directory.CreateDirectory(Path.Combine(Home, "100% (x86) & more")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "tool.cmd"), $"@\"{Probe}\" --env DB__PASSWORD -- %*\r\n@exit /b %ERRORLEVEL%\r\n", TestContext.Current.CancellationToken);
        string[] arguments = ["plain", "a b", string.Empty, "x&echo injected", "%PATH%", "%cd%", "100%", "!PATH!", "^", "(a)", "a|b>c<d", "say \"hi\" & go", "C:\\dir\\", "C:\\a b\\", "\\\"", "a=b,c;d", "--port=3"];

        var result = await RunAsync(["run", Key, "--", "tool", .. arguments], new Dictionary<string, string> { ["PATH"] = folder });

        result.ExitCode.ShouldBe(0, result.ToString());
        var printed = Printed(result);
        printed["arguments"]!.AsArray().Select(argument => argument!.GetValue<string>()).ShouldBe(arguments);
        Variables(printed)["DB__PASSWORD"].ShouldBe(Secret);
    }

    // A supervisor or a container stops sform alone: the command gets the signal, and sform waits for its end.
    [Theory]
    [InlineData("TERM", "SIGTERM")]
    [InlineData("INT", "SIGINT")]
    public async Task ASignal_GoesOnToTheCommand(string signal, string received)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no such signals.");
        }

        Resolve(new JsonObject { ["a"] = "1" });
        Directory.CreateDirectory(Home);
        var ready = Path.Combine(Home, "ready");

        var result = await RunAsync(
            ["run", Key, "--", Probe, "--wait", ready],
            onStarted: async process =>
            {
                while (!File.Exists(ready) && !process.HasExited)
                {
                    await Task.Delay(50, TestContext.Current.CancellationToken);
                }

                using var kill = Process.Start("kill", ["-" + signal, process.Id.ToString()]);
                await kill.WaitForExitAsync(TestContext.Current.CancellationToken);
            });

        result.ExitCode.ShouldBe(7, result.ToString());
        result.Lines[1].ShouldBe(received);
    }

    // PowerShell drops the first -- in front of a script, as the sform.ps1 of npm is one.
    [Fact]
    public async Task WithoutTheSeparator_TheCommandStartsAtItsProgram()
    {
        Resolve(new JsonObject { ["a"] = "1" });

        var result = await RunAsync(["run", Key, "--prefix", "APP_", Probe, "--env", "APP_A", "--", "--prefix", "x"]);

        result.ExitCode.ShouldBe(0, result.ToString());
        Variables(Printed(result)).ShouldBe(new Dictionary<string, string?> { ["APP_A"] = "1" });
        Printed(result)["arguments"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public async Task TheHelp_GoesToTheOutput()
    {
        var result = await RunAsync(["run", "--help"]);

        result.ExitCode.ShouldBe(ExitCodes.SUCCESS, result.ToString());
        result.Output.ShouldContain("Usage: sform run");
        result.Error.ShouldBeEmpty();
    }
}
