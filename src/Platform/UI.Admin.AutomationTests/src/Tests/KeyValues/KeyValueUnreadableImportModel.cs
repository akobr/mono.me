namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueImportExportTests.KeyValues_ImportUnreadableText_StaysOnSource in
// KeyValueImportExportTests.json: a text of no format that Import knows, a valid .env line, and an .env line whose key
// is against the grammar.
public sealed record KeyValueUnreadableImportModel(string Unreadable, string ValidLine, string InvalidLine);
