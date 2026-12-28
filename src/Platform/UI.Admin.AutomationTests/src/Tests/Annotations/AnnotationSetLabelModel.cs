namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationCatalogTests.AnnotationBulkBar_SelectedRows_ChangeDeleteAndUndo in AnnotationCatalogTests.json:
// three annotations whose keys share a prefix, the filter of the prefix, which lists them, and the new label that the bulk
// bar adds and removes.
public sealed record AnnotationSetLabelModel(string[] Keys, string Filter, string Label);
