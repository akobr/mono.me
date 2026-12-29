using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Telemetry;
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
        Resolve(new JsonObject { ["port"] = 3000, ["unset"] = Secret, ["same"] = "1" });
        var variables = new Dictionary<string, string> { ["PORT"] = "4000", ["SAME"] = "1" };

        var kept = await RunAsync(["run", Key, "--", Probe, "--env", "PORT", "--env", "UNSET"], variables);
        var replaced = await RunAsync(["run", Key, "--override", "--", Probe, "--env", "PORT"], variables);

        kept.ExitCode.ShouldBe(0, kept.ToString());
        Variables(Printed(kept)).ShouldBe(new Dictionary<string, string?> { ["PORT"] = "4000", ["UNSET"] = Secret });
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
            onStarted: async (process, cancellationToken) =>
            {
                while (!File.Exists(ready) && !process.HasExited)
                {
                    await Task.Delay(50, cancellationToken);
                }

                await SformProcess.SendSignalAsync(process, signal, cancellationToken);
            });

        result.ExitCode.ShouldBe(7, result.ToString());
        result.Lines[1].ShouldBe(received);
    }

    // A stop button ends sform alone, and Windows tells no child of it.
    [Fact]
    public async Task OnWindows_TheCommandEnds_WhenSformIsKilled()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Linux and macOS have no job objects; SIGTERM goes on to the command there.");
        }

        Resolve(new JsonObject { ["a"] = "1" });
        Directory.CreateDirectory(Home);
        var ready = Path.Combine(Home, "ready");

        // The run is over when nothing has its output any more, so when the command has ended too.
        var result = await RunAsync(
            ["run", Key, "--", Probe, "--wait", ready],
            onStarted: async (process, cancellationToken) =>
            {
                while (!File.Exists(ready) && !process.HasExited)
                {
                    await Task.Delay(50, cancellationToken);
                }

                process.Kill();
            });

        // The one line it prints at the start: a command that waits to its end prints another.
        Printed(result)["arguments"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task OnWindows_WhatTheCommandLeftRunning_GoesOn()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Linux and macOS have no job objects.");
        }

        Directory.CreateDirectory(Home);
        var ready = Path.Combine(Home, "ready");
        var command = new ProcessStartInfo("cmd.exe", $"/d /s /c \"start \"\" /b \"{Probe}\" --wait \"{ready}\" > nul 2>&1\"");

        var exitCode = await Program.RunChildAsync(command, new CommandRun(), new RecordedTelemetry());

        exitCode.ShouldBe(0);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        // Written after the end of the run, or a moment before it.
        while (!File.Exists(ready))
        {
            await Task.Delay(50, timeout.Token);
        }

        using var left = Process.GetProcessById(int.Parse(await File.ReadAllTextAsync(ready, timeout.Token), CultureInfo.InvariantCulture));
        left.HasExited.ShouldBeFalse();
        left.Kill();
        await left.WaitForExitAsync(timeout.Token);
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

    // The command may be sform itself, or an app that reads its configuration with an SDK.
    [Fact]
    public async Task TheCredentialsOfSform_StayInTheEnvironment()
    {
        Resolve(new JsonObject { ["a"] = "1" });

        var result = await RunAsync(["run", Key, "--", Probe, "--env", "STORYTELLER_ENDPOINT", "--env", "STORYTELLER_API_KEY"]);

        result.ExitCode.ShouldBe(0, result.ToString());
        Variables(Printed(result)).ShouldBe(SformProcess.MachineVariables(Api.BaseUrl).ToDictionary(variable => variable.Key, variable => (string?)variable.Value));
    }

    // The usage event is about sform: the exit code of the command is not in it.
    [Fact]
    public async Task TheUsageEvent_HasNothingOfTheCommand()
    {
        var run = new CommandRun();
        var telemetry = new RecordedTelemetry();
        var command = new ProcessStartInfo(Probe, ["--exit", "7"]) { RedirectStandardOutput = true };

        var exitCode = await Program.RunChildAsync(command, run, telemetry);

        exitCode.ShouldBe(7);
        telemetry.Sent.ShouldBe([(run, ExitCodes.SUCCESS)]);
    }

    [Fact]
    public async Task TheHelp_GoesToTheOutput()
    {
        var result = await RunAsync(["run", "--help"]);

        result.ExitCode.ShouldBe(ExitCodes.SUCCESS, result.ToString());
        result.Output.ShouldContain("Usage: sform run");
        result.Error.ShouldBeEmpty();
    }

    private sealed class RecordedTelemetry : ICommandTelemetry
    {
        public string? InstallationId => null;

        public List<(CommandRun Run, int ExitCode)> Sent { get; } = [];

        public Task SendAsync(CommandRun run, int exitCode)
        {
            Sent.Add((run, exitCode));
            return Task.CompletedTask;
        }
    }
}
