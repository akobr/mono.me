namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_Labels_CreateReuseAndFilter in AnnotationFormTests.json: two subjects,
// each with the filter that lists it, the new label that both get, and the filter of the label.
public sealed record AnnotationLabelModel(AnnotationFilterModel First, AnnotationFilterModel Second, string Label, string LabelFilter);
