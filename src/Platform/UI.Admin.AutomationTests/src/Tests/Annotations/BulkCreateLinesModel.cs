namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationBulkCreateTests.BulkCreate_CompactLines_CreatesMissingAncestors in AnnotationBulkCreateTests.json:
// the two lines typed into Bulk create, the key of an execution and the compact line of a usage of the same subject
// (<subject>.<responsibility>, without the type code), and the filter of that subject.
public sealed record BulkCreateLinesModel(string Execution, string CompactLine, string Filter);
