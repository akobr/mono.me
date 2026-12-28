using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueVersionTests.KeyValues_JsonVersions_LoadOnDemandAndCompare in KeyValueVersionTests.json: the
// key, the content type picked for it (its label in the dialog), and the JSON documents of its two versions.
public sealed record KeyValueJsonVersionsModel(string Key, string ContentType, JsonObject Value, JsonObject NewValue);
