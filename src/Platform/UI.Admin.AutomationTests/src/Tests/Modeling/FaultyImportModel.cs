namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingExportImportTests.Import_FaultyArchive_ReportsEveryProblem in ModelingExportImportTests.json:
// the text file named like a zip, which the upload refuses; the archive with a valid annotation, its configuration, an
// invalid annotation and a file that is no document; the key of the invalid annotation; and the kind the check leaves
// out, which excludes the configuration.
public sealed record FaultyImportModel(ArchivedFile NotAZip, ImportArchive Archive, string Invalid, string ExcludedKind);
