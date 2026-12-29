using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace _42.Platform.Cli.UnitTests;

// The built sform as a process, for the tests that need its real streams, exit code or children. Its standard input,
// output and error are redirected, and it gets nothing of the machine that the tests run on.
internal static class SformProcess
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    // What the configurations of the tests become as variables: one of the machine would win over the configuration.
    private static readonly HashSet<string> ConfiguredNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "A", "APP_A", "DB__HOST", "DB__PASSWORD", "DB__PORT", "DB__TLS", "NOTE", "PASSWORD", "PORT", "PUBLIC", "SAME", "UNSET",
    };

    // Runs sform to its end; onStarted gets the process, for a test that sends it a signal, and the token of the timeout.
    public static async Task<SformProcessResult> RunAsync(
        string home,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string>? variables = null,
        string? input = null,
        Func<Process, CancellationToken, Task>? onStarted = null)
    {
        var startInfo = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };

        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "42.Platform.Cli.dll"));

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        // Nothing of the machine the tests run on: no sign-in, no state, no telemetry, no user secrets.
        foreach (var name in startInfo.Environment.Keys.Where(IsInherited).ToList())
        {
            startInfo.Environment.Remove(name);
        }

        startInfo.Environment["SFORM_HOME"] = home;
        startInfo.Environment["DO_NOT_TRACK"] = "1";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("sform did not start.");

        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input);
        }

        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            await (onStarted?.Invoke(process, timeout.Token) ?? Task.CompletedTask);
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new SformProcessResult(process.ExitCode, await output, await error);
    }

    // As a supervisor or a terminal without one of its own sends it: to sform alone. Not on Windows.
    public static async Task SendSignalAsync(Process process, string signal, CancellationToken cancellationToken)
    {
        using var kill = Process.Start("kill", ["-" + signal, process.Id.ToString(CultureInfo.InvariantCulture)]);
        await kill.WaitForExitAsync(cancellationToken);
    }

    // The API key of machine m1 of org1.proj1, which signs in without a call.
    public static Dictionary<string, string> MachineVariables(string endpoint)
    {
        var machine = Convert.ToBase64String(Encoding.UTF8.GetBytes("org1:proj1:m1")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return new Dictionary<string, string>
        {
            ["STORYTELLER_ENDPOINT"] = endpoint,
            ["STORYTELLER_API_KEY"] = $"2s.{machine}.not-a-real-secret",
        };
    }

    // A port nothing listens on: bound, then released.
    public static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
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

    private static bool IsInherited(string name)
    {
        return name.StartsWith("STORYTELLER_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("SFORM_", StringComparison.OrdinalIgnoreCase)
            || name.Equals("BROWSER", StringComparison.OrdinalIgnoreCase)
            || name.Equals("DOTNET_ENVIRONMENT", StringComparison.OrdinalIgnoreCase)
            || ConfiguredNames.Contains(name);
    }
}
