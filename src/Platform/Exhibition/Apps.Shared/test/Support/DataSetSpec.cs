using System.IO.Abstractions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The spec of the data set "exhibit", which prints two resolved documents in full. The project links the file into
// the output folder, so the documents are read from the spec itself and no copy can drift from it.
internal static class DataSetSpec
{
    private const string FilePath = "exhibit-spec/demo-data-set.md";

    // The JSON block that follows the command 'sform story config {key} --resolved'.
    public static JObject ReadResolvedDocument(IFileSystem fileSystem, string key)
    {
        var path = fileSystem.Path.Combine([AppContext.BaseDirectory, .. FilePath.Split('/')]);
        var lines = fileSystem.File.ReadAllLines(path);
        var command = Array.FindIndex(lines, line => line.Trim() == $"sform story config {key} --resolved");

        if (command < 0)
        {
            throw new InvalidDataException($"The spec of the data set prints no resolved document of '{key}'.");
        }

        var start = Array.FindIndex(lines, command, line => line.Trim() == "```json");
        var end = start < 0 ? -1 : Array.FindIndex(lines, start + 1, line => line.Trim() == "```");

        if (end < 0)
        {
            throw new InvalidDataException($"The spec of the data set has no JSON block after the command of '{key}'.");
        }

        // dates stay strings, as they are printed
        using var reader = new JsonTextReader(new StringReader(string.Join('\n', lines[(start + 1)..end]))) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }
}
