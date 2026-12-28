namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingExportImportTests.Export_KindsAndGitFormat_ShapeTheArchive in ModelingExportImportTests.json:
// the kinds the first export keeps, in the order of the cards and of export.json's Include, and the format of the
// second export, which has every kind. The toast that the test looks for counts the annotations and the templates, so another
// choice of kinds needs another toast.
public sealed record ExportSelectionModel(string[] Kinds, string Format);
