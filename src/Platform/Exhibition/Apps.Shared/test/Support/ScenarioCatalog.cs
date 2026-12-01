using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using JsonSerializer = System.Text.Json.JsonSerializer;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The Director's catalog of scenarios and the baseline of the stage, read from the files that a test project links
// into its output (Scenarios\*.json), and their writes on the stage in memory.
internal sealed class ScenarioCatalog
{
    // The folder of the files below the output folder of a test project.
    public const string FolderName = "Scenarios";

    private const string BaselineFileName = "_baseline.json";

    // A file whose name starts with an underscore is the Director's own (the baseline, the order of the catalog).
    private const char NotAScenario = '_';

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private ScenarioCatalog(IReadOnlyList<Scenario> scenarios, IReadOnlyList<ScenarioWrite> baseline)
    {
        Scenarios = scenarios;
        Baseline = baseline;
    }

    // By id, ordinally.
    public IReadOnlyList<Scenario> Scenarios { get; }

    // The writes that are applied only, before anything else.
    public IReadOnlyList<ScenarioWrite> Baseline { get; }

    public static ScenarioCatalog Load(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var folder = fileSystem.Path.Combine(AppContext.BaseDirectory, FolderName);

        if (!fileSystem.Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The output folder has no {FolderName}: link the scenario files of the Director into the test project.");
        }

        var scenarios = new List<Scenario>();
        IReadOnlyList<ScenarioWrite> baseline = [];

        foreach (var path in fileSystem.Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            var name = fileSystem.Path.GetFileName(path);
            var text = fileSystem.File.ReadAllText(path);

            if (string.Equals(name, BaselineFileName, StringComparison.Ordinal))
            {
                baseline = Read<BaselineFile>(text, path).Writes;
            }
            else if (!name.StartsWith(NotAScenario))
            {
                scenarios.Add(Read<Scenario>(text, path));
            }
        }

        return new ScenarioCatalog(scenarios, baseline);
    }

    // One write on the stage, as the Director sends it to the platform. False when it changed nothing.
    public static bool Apply(ExhibitStage stage, ScenarioWrite write, JsonElement body)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(write);

        var token = ToToken(body);

        return write.Kind switch
        {
            "ConfigurationPatch" => stage.PatchConfiguration(write.Key, (JArray)token),
            "AnnotationPatch" => stage.PatchAnnotation(write.Key, (JObject)token),
            "KeyValueSet" => stage.SetKeyValue(write.Key, token.Value<string>("Value")!, token.Value<string>("ContentType")),
            _ => throw new InvalidDataException($"The write of '{write.Key}' has the unknown kind '{write.Kind}'."),
        };
    }

    public Scenario Find(string id)
    {
        return Scenarios.FirstOrDefault(scenario => scenario.Id == id)
            ?? throw new InvalidDataException($"The catalog has no scenario '{id}'.");
    }

    // The scenarios with at least one effect that names the application.
    public IReadOnlyList<Scenario> WithEffectsOn(string app)
    {
        return [.. Scenarios.Where(scenario => scenario.Steps.Any(step => step.Effects.Any(effect => effect.App == app)))];
    }

    // The stage as the Director leaves it after its start: the two dates of the set cleared.
    public void ApplyBaseline(ExhibitStage stage)
    {
        foreach (var write in Baseline)
        {
            Apply(stage, write, write.Apply);
        }
    }

    private static T Read<T>(string text, string path)
    {
        return JsonSerializer.Deserialize<T>(text, Options)
            ?? throw new InvalidDataException($"The file '{path}' holds no JSON object.");
    }

    // Dates stay the strings they are, and a null stays a null: a merge patch clears a member with it.
    private static JToken ToToken(JsonElement element)
    {
        using var reader = new JsonTextReader(new StringReader(element.GetRawText())) { DateParseHandling = DateParseHandling.None };
        return JToken.Load(reader);
    }

    private sealed record BaselineFile(IReadOnlyList<ScenarioWrite> Writes);
}
