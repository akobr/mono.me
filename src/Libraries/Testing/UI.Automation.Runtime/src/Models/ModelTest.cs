using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Models;

// The test of input.json and output.json, with the fields of timeline.json and its variant (TestIdentity.Variant).
public sealed record ModelTest(
    string Id,
    string Class,
    string Method,
    string DisplayName,
    string? Variant,
    IReadOnlyList<TestCaseLink> Cases)
{
    // Indented JSON with camelCase names, the relaxed encoder (a reader sees <rst>, not \u003Crst\u003E), nulls written,
    // enums as their names; unknown properties are ignored when read.
    internal static JsonSerializerOptions FileOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };

    // The same for reading, but the names differ by their case: an output that has "id" and "ID", or a command run for
    // rst.a and then for rst.A, holds two values and not one.
    internal static JsonSerializerOptions ReadOptions { get; } = new(FileOptions) { PropertyNameCaseInsensitive = false };

    public static ModelTest Of(TestIdentity test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return new ModelTest(test.Id, test.ClassName, test.MethodName, test.DisplayName, test.Variant, test.Cases);
    }

    // A model file as text: every string value and property name redacted before it is serialized, because the redactor
    // does not know the relaxed form of a secret with <, & or '.
    internal static string Write(object file, Func<string?, string>? redact)
    {
        var node = JsonSerializer.SerializeToNode(file, file.GetType(), FileOptions);
        if (redact is not null)
        {
            node = JsonStrings.Map(node, text => redact(text), JsonStrings.Numbered);
        }

        return node is null ? "null" : node.ToJsonString(FileOptions);
    }

    // The schema of a model file, or an InvalidDataException that names what it found.
    internal static JsonObject ReadSchema(string json, string schema, string file)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{file} is not valid JSON: {exception.Message}", exception);
        }

        if (node is not JsonObject root)
        {
            throw new InvalidDataException($"{file} must hold a JSON object.");
        }

        string? found;
        try
        {
            found = root["schema"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // A JsonObject finds a name that it has twice, or a text that is no Unicode, only when it is read.
            throw new InvalidDataException($"{file} cannot be read: {exception.Message}", exception);
        }

        if (!string.Equals(found, schema, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{file} has the schema {found ?? "(none)"}, not {schema}.");
        }

        return root;
    }
}
