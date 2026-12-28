using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// An annotation in an archive that a test imports, in the model of the test: its key, its title and, when given, its
// own configuration and its annotation schema, each a file of the archive.
public sealed record ArchivedAnnotation(string Key, string Title, JsonObject? Configuration = null, JsonObject? Schema = null);
