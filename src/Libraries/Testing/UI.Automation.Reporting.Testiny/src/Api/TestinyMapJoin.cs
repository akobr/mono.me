using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// A map of a find request (MapJoin): the entities of a mapping to add to each result, e.g. testcase and
// testcase_folder for the folder of a case, as testcase_folder_testcase_values.
internal sealed record TestinyMapJoin(
    [property: JsonPropertyName("entities")] IReadOnlyList<string> Entities,
    [property: JsonPropertyName("idOnly")] bool? IdOnly = null);
