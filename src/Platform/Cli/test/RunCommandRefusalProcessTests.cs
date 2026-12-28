using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests;

// When sform run starts nothing: it says why on the error output, leaves the standard output, which belongs to the command,
// empty, and names no value.
public sealed class RunCommandRefusalProcessTests : RunCommandProcessTestBase
{
    [Fact]
    public async Task WithheldSecrets_StartNothing()
    {
        var content = Envelope(new JsonObject { ["password"] = "@(db.password, vault)", ["public"] = Secret });
        Api.Reply(ResolvedPath, 200, content, "mtls-required");
        Api.Reply(EffectivePath, 200, content);

        var result = await RunAsync(["run", Key, "--", Probe]);

        ShouldHaveStartedNothing(result, ExitCodes.ERROR_WRONG_INPUT);
        result.Error.ShouldStartWith("The API withheld the secrets of the configuration (mtls-required)");
    }

    // The messages of Program, which go to the standard output for every other command.
    [Theory]
    [InlineData(401, ExitCodes.WARNING_UNAUTHORIZED_ACCESS)]
    [InlineData(403, ExitCodes.WARNING_UNAUTHORIZED_ACCESS)]
    [InlineData(404, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(422, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(500, ExitCodes.ERROR_SERVICE_FAILURE)]
    public async Task AFailedRead_StartsNothing_AndLeavesTheOutputEmpty(int status, int exitCode)
    {
        Api.Reply(ResolvedPath, status, """{"Message":"The stand-in refuses.","ErrorCode":"StandIn"}""");

        var result = await RunAsync(["run", Key, "--", Probe]);

        ShouldHaveStartedNothing(result, exitCode);
        result.Error.Split('\n').Length.ShouldBeGreaterThan(2);
    }

    [Fact]
    public async Task AServiceThatDoesNotAnswer_StartsNothing()
    {
        var baseUrl = $"http://127.0.0.1:{SformProcess.ClosedPort()}/api";

        var result = await SformProcess.RunAsync(Home, ["run", Key, "--", Probe], SformProcess.MachineVariables(baseUrl));

        ShouldHaveStartedNothing(result, ExitCodes.ERROR_SERVICE_FAILURE);
        result.Error.ShouldContain("The 2S platform could not be reached");
    }

    [Theory]
    [InlineData("--port", "3000")]
    [InlineData("--", "-x")]
    public async Task ACommandLineThatDoesNotParse_StartsNothing(params string[] args)
    {
        var result = await RunAsync(["run", Key, .. args]);

        // -1, as a process ends with it on Linux and macOS.
        ShouldHaveStartedNothing(result, OperatingSystem.IsWindows() ? ExitCodes.ERROR_INPUT_PARSING : 255);
        Api.Requests.ShouldNotContain(ResolvedPath);
    }

    [Fact]
    public async Task AProgramThatTheSystemRefuses_IsNamed()
    {
        Resolve(new JsonObject { ["password"] = Secret });
        Directory.CreateDirectory(Home);
        var broken = Path.Combine(Home, "broken.exe");
        await File.WriteAllTextAsync(broken, "no program", TestContext.Current.CancellationToken);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(broken, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        var result = await RunAsync(["run", Key, "--", broken, Secret]);

        ShouldHaveStartedNothing(result, ExitCodes.ERROR_WRONG_INPUT);
        result.Error.ShouldStartWith($"'{broken}' could not be started: ");
    }

    // McMaster writes its hint to the standard output while it parses.
    [Theory]
    [InlineData("--prefix")]
    [InlineData("--prefix", "A_", "--prefix", "B_", "--", "x")]
    [InlineData("--override=x", "--", "x")]
    public async Task AnOptionWithAWrongValue_StartsNothing(params string[] args)
    {
        var result = await RunAsync(["run", Key, .. args]);

        ShouldHaveStartedNothing(result, OperatingSystem.IsWindows() ? ExitCodes.ERROR_INPUT_PARSING : 255);
        result.Error.ShouldContain("Specify --help for a list of available options and commands.");
    }

    // Before there is a host, and so before the command line is parsed.
    [Fact]
    public async Task AHomeThatSformCannotUse_StartsNothing()
    {
        var result = await RunAsync(["run", Key, "--", Probe], new Dictionary<string, string> { ["SFORM_HOME"] = "relative" });

        ShouldHaveStartedNothing(result, ExitCodes.ERROR_WRONG_INPUT);
        result.Error.ShouldStartWith("! SFORM_HOME must be an absolute path");
    }

    // Ctrl+C while sform reads the configuration: the host answers it with 0, and the prepared command must not start.
    [Fact]
    public async Task AnInterruptBeforeTheStart_StartsNothing()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no such signals.");
        }

        Resolve(new JsonObject { ["password"] = Secret });
        var asked = Api.Hold(ResolvedPath);

        var result = await RunAsync(
            ["run", Key, "--", Probe],
            onStarted: async (process, cancellationToken) =>
            {
                await asked.WaitAsync(cancellationToken);
                await SformProcess.SendSignalAsync(process, "INT", cancellationToken);
                await Task.Delay(500, cancellationToken);
                Api.Release();
            });

        ShouldHaveStartedNothing(result, ExitCodes.WARNING_ABORTED);
    }

    private void ShouldHaveStartedNothing(SformProcessResult result, int exitCode)
    {
        result.ExitCode.ShouldBe(exitCode, result.ToString());
        result.Output.ShouldBeEmpty(result.ToString());
        result.Error.TrimEnd().ShouldEndWith("Nothing was started.", customMessage: result.ToString());
        result.Error.ShouldNotContain("s3cr3t");
        result.Error.ShouldNotContain("Total mayhem");
        ShouldKeepNoValue();
    }
}
