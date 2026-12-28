using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueImportExportTests.KeyValues_ImportDocumentThenFlat_PlansEachAction in
// KeyValueImportExportTests.json: the name of the imported file, its key/value document, and the flat JSON object that
// is imported over it, which keeps one of its pairs, changes one, adds one and does not list the secret.
public sealed record KeyValueDocumentModel(string FileName, JsonObject Document, JsonObject Flat);
