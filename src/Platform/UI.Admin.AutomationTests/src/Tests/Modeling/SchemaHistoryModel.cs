namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// The model of ModelingSchemaTests.Schemas_VersionsAndDelete_KeepHistoryToRestore in ModelingSchemaTests.json: the
// annotation the test creates, the responsibility <rst>, and the two versions of its schema.
public sealed record SchemaHistoryModel(string Annotation, SchemaVersions Schemas);
