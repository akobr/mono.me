namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of the tests of ModelingExportImportTests that import archives of valid documents, in
// ModelingExportImportTests.json: the archives, in the order the test imports them.
public sealed record ImportedArchivesModel(ImportArchive[] Archives);
