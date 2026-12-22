using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Running;

namespace _42.Platform.Cli.Automation.Steps;

// Exports of a configuration with sform, as a pipeline runs them. A step class does what a user does and never narrates:
// the test calls Step(n, "…"), then the method.
public sealed class ConfigurationExportSteps(SformSession sform)
{
    // Runs "sform story config export <key> --export <file> --format json" as the machine and returns the document of the
    // file. The machine's variables name the project and the view, so the command has no -p and -v. file is relative to
    // the working directory. Fails with the run's output when sform does not end with 0, and names the file when it is
    // not a JSON object.
    public async Task<JsonObject> ExportAsync(MachineCredentials machine, string key, string file)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        var result = (await sform.RunAsync(machine, "story", "config", "export", key, "--export", file, "--format", "json")).ShouldSucceed();
        var path = sform.FileSystem.Path.Combine(sform.WorkingDirectory, file);
        if (!sform.FileSystem.File.Exists(path))
        {
            throw result.Fail($"wrote no file {file} into the working directory");
        }

        // The message names the file and why, never its text: a resolved configuration may hold a secret.
        JsonNode? document;
        try
        {
            document = JsonNode.Parse(await sform.FileSystem.File.ReadAllTextAsync(path));
        }
        catch (JsonException exception)
        {
            throw result.Fail($"wrote {file}, which is not a JSON object: {exception.Message}");
        }

        return document as JsonObject
            ?? throw result.Fail($"wrote {file}, which is not a JSON object but {(document is null ? "null" : document.GetValueKind().ToString())}");
    }
}
