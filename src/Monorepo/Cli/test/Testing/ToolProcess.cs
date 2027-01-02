using System.Diagnostics;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// Starts the built tool as a process of its own, without a terminal, as a pipeline does.
/// </summary>
internal static class ToolProcess
{
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(string folder, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "42.Monorepo.Cli.dll"), .. arguments])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // The tests can run in a job of GitHub Actions, and this repository is not the one of the job.
        startInfo.Environment.Remove("GITHUB_ACTIONS");

        using var process = Process.Start(startInfo).ShouldNotBeNull();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output, error);
    }
}
