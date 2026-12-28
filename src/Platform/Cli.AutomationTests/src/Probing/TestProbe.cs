using System.Reflection;
using System.Text.Json.Nodes;
using _42.Platform.Cli.Automation.Running;

namespace _42.Platform.Cli.AutomationTests.Probing;

// The program that sform run starts in the tests: 42.Platform.Cli.TestProbe (src/Platform/Cli/testprobe), the one of the
// unit tests of sform, built with the tests as a build output only. It prints one line of JSON: the arguments it does not
// know, the variables it is asked for and, with --input, its standard input; it ends with the code of --exit.
//   var run = await Sform([.. InProject("run", key), "--", .. TestProbe.Command("--env", "PLAIN", "--exit", "7")]);
//   var value = TestProbe.Variable(run, "PLAIN");
// The whole command goes after --, so the context options stand before it.
public static class TestProbe
{
    public const string MetadataKey = "ProbePath";

    // The 42.Platform.Cli.TestProbe.dll MSBuild recorded ([assembly: AssemblyMetadata("ProbePath", …)]).
    public static string? RecordedPath { get; } = typeof(TestProbe).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == MetadataKey)?.Value;

    // The dotnet host, the probe and its options, as sform run takes them after --.
    public static string[] Command(params string[] options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(RecordedPath))
        {
            throw new InvalidOperationException(
                "The path of the probe is unknown: the test assembly records none; build the tests with dotnet build, which builds src/Platform/Cli/testprobe too.");
        }

        return [DotnetHost.Resolve(), RecordedPath, .. options];
    }

    // The value of a variable the probe was asked for (--env); null when it was not set.
    public static string? Variable(SformResult run, string name)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return run.JsonNode()["variables"] is JsonObject variables && variables.ContainsKey(name)
            ? variables[name]?.GetValue<string>()
            : throw run.Fail($"has no variable {name} in the line of the probe");
    }

    // The arguments the probe does not know.
    public static IReadOnlyList<string> Arguments(SformResult run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.JsonNode()["arguments"]?.AsArray().Select(argument => argument!.GetValue<string>()).ToArray()
            ?? throw run.Fail("has no arguments in the line of the probe");
    }
}
