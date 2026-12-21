using System.IO.Abstractions;
using System.Text;
using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Planning;

// <ArtifactsPath>/<RunId>/plan.json, the plan of a run (RunPlan), next to results.jsonl: UTF-8 without a byte order
// mark, indented, every line ended by LF, the last one too. A run writes it before its first test (WriteForRun), with
// or without a target; a reader refuses another schema and a missing member, and ignores an unknown one, so a new
// member keeps the schema's version.
public static class RunPlanFile
{
    public const string FileName = "plan.json";

    private const string TemporaryExtension = ".tmp";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // Writes <runDirectory>/plan.json, canonical (RunPlan.Create), and returns its path. The text goes to plan.json.tmp
    // first and is then moved over plan.json, so a reader never sees half a plan. Throws ArgumentException for a plan
    // that Create refuses.
    public static string Write(IFileSystem fileSystem, string runDirectory, RunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentNullException.ThrowIfNull(plan);

        var canonical = RunPlan.Create(plan.Suite, plan.Filter, plan.Seed, plan.Tests);
        var text = JsonSerializer.Serialize(canonical, PlanJsonContext.Instance.RunPlan) + "\n";

        fileSystem.Directory.CreateDirectory(runDirectory);
        var path = fileSystem.Path.Combine(runDirectory, FileName);
        var temporary = path + TemporaryExtension;
        fileSystem.File.WriteAllText(temporary, text, Utf8);
        fileSystem.File.Move(temporary, path, overwrite: true);
        return path;
    }

    // Reads a plan back, sorted again (RunPlan.Create), so a plan edited by hand compares as one the writer wrote. Throws
    // FileNotFoundException for a missing file, and InvalidDataException for a file that is not JSON, has another schema
    // or none, misses a member, or holds what Create refuses.
    public static RunPlan Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!fileSystem.File.Exists(path))
        {
            throw new FileNotFoundException($"The plan {path} does not exist.", path);
        }

        try
        {
            // The schema first: the serializer would name the missing members of another schema, not the schema.
            using var document = JsonDocument.Parse(fileSystem.File.ReadAllText(path, Utf8));
            var schema = SchemaOf(document.RootElement);
            if (!string.Equals(schema, RunPlan.SchemaName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"{path} has the schema '{schema ?? "none"}', and this version reads '{RunPlan.SchemaName}'.");
            }

            var plan = document.RootElement.Deserialize(PlanJsonContext.Instance.RunPlan)
                ?? throw new InvalidDataException($"{path} is not a plan of a run: it holds no plan.");
            return RunPlan.Create(plan.Suite, plan.Filter, plan.Seed, plan.Tests);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new InvalidDataException($"{path} is not a plan of a run: {exception.Message}", exception);
        }
    }

    // What a run does with its plan: writes it into the run directory, logs its path ("Plan of the run: <path>"), and
    // compares it with the plan of Execution:ComparePlan when that is set, logging whether they differ and how. An error
    // is a warning of the log, never an exception, and a difference changes nothing else: a pull request often changes
    // the plan on purpose. Returns the path, or null when the plan was not written.
    public static string? WriteForRun(UiAutomationSettings settings, RunPlan plan, string runDirectory, IFileSystem fileSystem, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(logger);

        string path;
        try
        {
            path = Write(fileSystem, runDirectory, plan);
        }
        catch (Exception exception)
        {
            logger.LogWarning("The plan of the run was not written: {Message}", exception.Message);
            return null;
        }

        logger.LogInformation("Plan of the run: {Path}", path);
        if (!string.IsNullOrWhiteSpace(settings.Execution.ComparePlan))
        {
            Compare(settings, plan, fileSystem, logger);
        }

        return path;
    }

    private static void Compare(UiAutomationSettings settings, RunPlan plan, IFileSystem fileSystem, ILogger logger)
    {
        var other = settings.Execution.ComparePlan!;
        IReadOnlyList<PlanChange> changes;
        try
        {
            other = settings.ResolvePath(other);
            changes = RunPlan.Compare(Read(fileSystem, other), plan);
        }
        catch (Exception exception)
        {
            logger.LogWarning("The plan was not compared with {Path}: {Message}", other, exception.Message);
            return;
        }

        if (changes.Count == 0)
        {
            logger.LogInformation("The plan is the same as {Path}.", other);
            return;
        }

        var lines = string.Join(Environment.NewLine, changes);
        logger.LogInformation("The plan differs from {Path}, {Count} change(s):{NewLine}{Changes}", other, changes.Count, Environment.NewLine, lines);
    }

    // The value of the member schema of a JSON object, its JSON text when it is not a string; null without one.
    private static string? SchemaOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schema", out var schema) || schema.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return schema.ValueKind == JsonValueKind.String ? schema.GetString() : schema.GetRawText();
    }
}
