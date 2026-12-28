using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The documents of the area's models as texts: as a test types them, and as an editor shows one member of them. An editor
// shows a typed text unchanged until the save, so the layout matters. Only what JSON must escape is escaped, so a binding
// reads "@config(\"/base\")", and the lines end with \n on every system.
internal static class ConfigurationText
{
    private static readonly JsonSerializerOptions Unindented = new()
    {
        WriteIndented = true,
        IndentSize = 0,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions TwoSpaces = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The document on one line, as the cases write it: {"count": 2, "extra": true}. The line breaks it drops are those of
    // the layout: a string holds its own escaped.
    public static string OneLine(JsonObject document)
    {
        return document.ToJsonString(Unindented)
            .Replace(",\n", ", ", StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
    }

    // The document indented by two spaces, as the admin UI writes JSON.
    public static string Indented(JsonObject document)
    {
        return document.ToJsonString(TwoSpaces);
    }

    // A member as a JSON editor shows it: "count": 2.
    public static string Member(JsonObject document, string name)
    {
        return $"\"{name}\": {document[name]!.ToJsonString(TwoSpaces)}";
    }

    // The document as YAML, a line per member; its values are plain texts, numbers and flags.
    public static string Yaml(JsonObject document)
    {
        return string.Join('\n', document.Select(member => YamlMember(document, member.Key)));
    }

    // A member as a YAML editor shows it: count: 2.
    public static string YamlMember(JsonObject document, string name)
    {
        return $"{name}: {document[name]}";
    }
}
