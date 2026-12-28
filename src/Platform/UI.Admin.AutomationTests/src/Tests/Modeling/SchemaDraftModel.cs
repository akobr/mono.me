using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingTabsTests.Modeling_LeaveDirtySchemaEditor_AsksToDiscard in ModelingTabsTests.json: the
// responsibility the test creates, the schema it saves, and the change it leaves unsaved, once kept and once discarded.
public sealed record SchemaDraftModel(string Annotation, JsonObject Schema, TextChange Change);
