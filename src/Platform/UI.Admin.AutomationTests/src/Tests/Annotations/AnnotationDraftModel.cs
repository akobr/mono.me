namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_UnsavedChanges_RevertKeepOrDiscard in AnnotationFormTests.json: two
// subjects whose keys share a prefix, the filter of the prefix, which lists them, and the title that is typed for the first
// and never saved.
public sealed record AnnotationDraftModel(string[] Keys, string Filter, string Title);
