using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Clients;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests;

// The built sform started the way a program starts it: standard input, output and error all redirected, so on Windows
// the process has no console at all. Every themed line used to crash it there at Console.BufferWidth (exit 1, "Total
// mayhem"), before anything a test could read. The build of the CLI sits next to the tests (a project reference).
public sealed class ProgramProcessTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private readonly string _home = Path.Combine(Path.GetTempPath(), "sform-process-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AnInputError_IsWritten_AndEndsWithItsCode()
    {
        var result = await RunAsync(["account", "set", "-p", "bad"]);

        result.ExitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT, result.ToString());
        result.Output.ShouldContain("! 'bad' is no project key; it takes <organization>.<project>.");
        result.Output.ShouldNotContain("Total mayhem");
    }

    // SGN-MSI-01 without an API: an API key signs in without a call, and the summary has a header.
    [Fact]
    public async Task AMachineSignIn_WritesItsHeaderAndSummary()
    {
        var result = await RunAsync(["account"], MachineVariables($"http://127.0.0.1:{ClosedPort()}/api"));

        result.ExitCode.ShouldBe(ExitCodes.SUCCESS, result.ToString());
        result.Lines.ShouldContain("# Machine sign-in");
        result.Lines.ShouldContain("  Signed in as machine m1 with an API key (STORYTELLER_API_KEY).");
        result.Lines.ShouldContain("  Project org1.proj1 with default view.");
        result.Output.ShouldNotContain("not-a-real-secret");
    }

    // GEN-CLI-04, and SFORM_general__baseUrl: the API of the run is the closed port, which is a service failure.
    [Fact]
    public async Task AnUnreachableApi_IsAServiceFailure()
    {
        var baseUrl = $"http://127.0.0.1:{ClosedPort()}/api";

        var result = await RunAsync(["story", "-p", "org1.proj1"], new Dictionary<string, string> { ["SFORM_general__baseUrl"] = baseUrl });

        result.ExitCode.ShouldBe(ExitCodes.ERROR_SERVICE_FAILURE, result.ToString());
        result.Output.ShouldContain("! The 2S platform could not be reached: ");
        result.Output.ShouldContain($"The API is {baseUrl} ");
        result.Output.ShouldNotContain("Total mayhem");
    }

    // GEN-CLI-01: the help of the key/value tree. KeyValueListCommand, the parent of every kv command, once took an
    // optional TimeProvider that the container did not have, so every kv command line (--help too) exited with 1.
    [Theory]
    [InlineData("story", "kv", "--help")]
    [InlineData("story", "key-values", "get", "--help")]
    [InlineData("story", "kv", "policy", "set", "--help")]
    public async Task TheHelpOfTheKeyValueCommands_IsWritten(params string[] args)
    {
        var result = await RunAsync(args);

        result.ExitCode.ShouldBe(ExitCodes.SUCCESS, result.ToString());
        result.Output.ShouldContain("Usage: sform storyteller kv");
        result.Output.ShouldNotContain("Total mayhem");
    }

    // GEN-CLI-05 without an API: the kv commands reach the API, whose closed port is a service failure, not a crash.
    [Theory]
    [InlineData("story", "kv", "get", "x", "-p", "org1.proj1")]
    [InlineData("story", "kv", "-p", "org1.proj1")]
    public async Task AKeyValueCommand_OfAMachine_ReachesTheApi(params string[] args)
    {
        var baseUrl = $"http://127.0.0.1:{ClosedPort()}/api";

        var result = await RunAsync(args, MachineVariables(baseUrl));

        result.ExitCode.ShouldBe(ExitCodes.ERROR_SERVICE_FAILURE, result.ToString());
        result.Output.ShouldContain("! The 2S platform could not be reached: ");
        result.Output.ShouldContain($"The API is {baseUrl} ");
        result.Output.ShouldNotContain("Total mayhem");
    }

    // The settings of sform itself from the platform (ClientConfigurationProvider): the first run asks the API of the run,
    // a machine's here, with the key of the platform's clients and without the machine's own; the second takes the cache.
    // The host is set locally, so no event of the test leaves the machine.
    [Fact]
    public async Task TheConfigurationOfSform_IsReadFromTheApiOfTheRun_Once()
    {
        using var api = new HttpListener();
        var baseUrl = $"http://localhost:{ClosedPort()}/api";
        api.Prefixes.Add($"{baseUrl}/");
        api.Start();
        var requests = new ConcurrentQueue<(string Path, string? Key, string? Authorization)>();
        var server = ServeAsync(api, requests, """{"Sform":{"SentryDsn":"","PostHogProjectToken":"phc_process-test"}}""");
        var variables = MachineVariables(baseUrl);
        variables["DO_NOT_TRACK"] = "0";
        variables["SFORM_telemetry__postHogHost"] = $"https://127.0.0.1:{ClosedPort()}";

        var first = await RunAsync(["account"], variables);
        var second = await RunAsync(["account"], variables);

        api.Stop();
        await server;
        first.ExitCode.ShouldBe(ExitCodes.SUCCESS, first.ToString());
        second.ExitCode.ShouldBe(ExitCodes.SUCCESS, second.ToString());
        requests.ShouldBe([("/api/internal/v1/clients/configuration", ClientsContract.Key, null)]);
        File.ReadAllText(Path.Combine(_home, "client-configuration.cache.json")).ShouldContain("phc_process-test");

        // The telemetry is on with the platform's token: its first run says so and keeps an installation id.
        first.Error.ShouldContain("sform sends anonymous usage data");
        File.Exists(Path.Combine(_home, "telemetry.json")).ShouldBeTrue();
    }

    // A machine of a kind that left the plan of its organization: its credential is right, so sform prints why it was
    // refused and who sees the plan, not the note about the credentials.
    [Fact]
    public async Task AMachineWhoseKindLeftThePlan_SeesWhy()
    {
        const string message = "The plan of the organization 'org1' doesn't include federated machines (FederatedMachines) any more.";

        var result = await RunRefusedAsync(["story", "config", "exe.shop.billing.prod", "--resolved", "-p", "org1.proj1"], HttpStatusCode.Forbidden, message, "FeatureNotInPlan");

        result.ExitCode.ShouldBe(ExitCodes.WARNING_UNAUTHORIZED_ACCESS, result.ToString());
        result.Lines.Where(line => line.Length > 0).ShouldBe([
            $"! {message}",
            "  Error code: FeatureNotInPlan",
            "  An Administrator sees the plan with 'sform account points get'. Every plan includes machines with an API key and secrets of the level Standard.",
        ]);
    }

    // What the command leaves to Program, as account points create does.
    [Fact]
    public async Task AFeatureThatIsNotOffered_SaysWhoDecides()
    {
        const string message = "This deployment doesn't offer federated machines (Federated).";

        var result = await RunRefusedAsync(["account", "machine", "machine-auth", "-p", "org1.proj1"], HttpStatusCode.Conflict, message, "FeatureNotOffered");

        result.ExitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT, result.ToString());
        result.Lines.Where(line => line.Length > 0).ShouldBe([
            $"! {message}",
            "  Error code: FeatureNotOffered",
            "  The operator of the platform decides this, not your project. An Administrator sees what is offered with 'sform account points get'.",
        ]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    // The API key of machine m1 of org1.proj1, which signs in without a call.
    private static Dictionary<string, string> MachineVariables(string endpoint)
    {
        var machine = Convert.ToBase64String(Encoding.UTF8.GetBytes("org1:proj1:m1")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return new Dictionary<string, string>
        {
            ["STORYTELLER_ENDPOINT"] = endpoint,
            ["STORYTELLER_API_KEY"] = $"2s.{machine}.not-a-real-secret",
        };
    }

    // Answers every request with the body until the listener stops.
    private static async Task ServeAsync(HttpListener listener, ConcurrentQueue<(string Path, string? Key, string? Authorization)> requests, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        while (true)
        {
            HttpListenerContext context;

            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            requests.Enqueue((context.Request.Url!.AbsolutePath, context.Request.Headers[ClientsContract.KeyHeader], context.Request.Headers["Authorization"]));
            context.Response.StatusCode = (int)status;
            context.Response.ContentType = "application/json";
            context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: true);
        }
    }

    // A port nothing listens on: bound, then released.
    private static int ClosedPort()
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

    // sform as machine m1 of an API that refuses every request.
    private async Task<ProcessResult> RunRefusedAsync(IReadOnlyList<string> args, HttpStatusCode status, string message, string errorCode)
    {
        using var api = new HttpListener();
        var baseUrl = $"http://localhost:{ClosedPort()}/api";
        api.Prefixes.Add($"{baseUrl}/");
        api.Start();
        var server = ServeAsync(api, new ConcurrentQueue<(string Path, string? Key, string? Authorization)>(), $$"""{"Message":"{{message}}","ErrorCode":"{{errorCode}}"}""", status);

        var result = await RunAsync(args, MachineVariables(baseUrl));

        api.Stop();
        await server;
        return result;
    }

    private async Task<ProcessResult> RunAsync(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? variables = null)
    {
        var startInfo = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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

        startInfo.Environment["SFORM_HOME"] = _home;
        startInfo.Environment["DO_NOT_TRACK"] = "1";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("sform did not start.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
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

        return new ProcessResult(process.ExitCode, await output, await error);
    }

    private static bool IsInherited(string name)
    {
        return name.StartsWith("STORYTELLER_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("SFORM_", StringComparison.OrdinalIgnoreCase)
            || name.Equals("BROWSER", StringComparison.OrdinalIgnoreCase)
            || name.Equals("DOTNET_ENVIRONMENT", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error)
    {
        public IReadOnlyList<string> Lines => Output.Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        public override string ToString()
        {
            return $"exit {ExitCode}{Environment.NewLine}stdout:{Environment.NewLine}{Output}{Environment.NewLine}stderr:{Environment.NewLine}{Error}";
        }
    }
}
