using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueImportExportTests.KeyValues_ImportReplaceUnderPrefix_UndoRestores in
// KeyValueImportExportTests.json: the pair outside the prefix, which no import may touch; the nested document of the first
// import, with the kept and the dropped pair; the flat document of the Replace, with the kept pair only; the text of "Only
// under prefix"; and the two pairs with their whole keys, as the import lists them.
public sealed record KeyValueReplaceModel(KeyValueEntry Outside, JsonObject Nested, JsonObject Flat, string OnlyUnderPrefix, KeyValueEntry Kept, KeyValueEntry Dropped);
