using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Shouldly;

namespace _42.Platform.Cli.UnitTests;

// A run of sform run as a process, with a stand-in API and the probe (testprobe) as the command.
public abstract class RunCommandProcessTestBase : IDisposable
{
    protected const string Key = "exe.shop.web.prod";
    protected const string Secret = "s3cr3t-välue \"with\" $all & %PATH%";
    protected const string ResolvedPath = $"v1/org1/proj1/default/configuration/{Key}/resolved";
    protected const string EffectivePath = $"v1/org1/proj1/default/configuration/{Key}";

    protected string Home { get; } = Path.Combine(Path.GetTempPath(), "sform-run-" + Guid.NewGuid().ToString("N"));

    protected StandInApi Api { get; } = new();

    protected static string Probe => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "42.Platform.Cli.TestProbe.exe" : "42.Platform.Cli.TestProbe");

    public void Dispose()
    {
        Api.Dispose();

        if (Directory.Exists(Home))
        {
            Directory.Delete(Home, recursive: true);
        }
    }

    protected static string Envelope(JsonObject content)
    {
        return new JsonObject { ["AnnotationKey"] = Key, ["Version"] = 4, ["Hash"] = "h4", ["Content"] = content }.ToJsonString();
    }

    protected static JsonObject Printed(SformProcessResult result)
    {
        result.Lines.Count.ShouldBe(2, result.ToString());
        result.Lines[1].ShouldBeEmpty();
        return JsonNode.Parse(result.Lines[0])!.AsObject();
    }

    protected static Dictionary<string, string?> Variables(JsonObject printed)
    {
        return printed["variables"]!.AsObject().ToDictionary(variable => variable.Key, variable => variable.Value?.GetValue<string>());
    }

    protected void Resolve(JsonObject content)
    {
        Api.Reply(ResolvedPath, 200, Envelope(content));
    }

    protected Task<SformProcessResult> RunAsync(
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string>? variables = null,
        string? input = null,
        Func<Process, CancellationToken, Task>? onStarted = null)
    {
        var all = SformProcess.MachineVariables(Api.BaseUrl);

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            all[name] = value;
        }

        return SformProcess.RunAsync(Home, args, all, input, onStarted);
    }

    // Neither a log nor a cache of the run holds a value.
    protected void ShouldKeepNoValue()
    {
        if (!Directory.Exists(Home))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories))
        {
            File.ReadAllText(file).ShouldNotContain("s3cr3t", customMessage: file);
        }
    }
}
