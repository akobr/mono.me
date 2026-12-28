namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_JsonAndYaml_EditAndGuardKeyFields in AnnotationFormTests.json: the title
// that the test sets in the subject's JSON document, and the key that it writes over the subject's own, which is refused.
public sealed record AnnotationDocumentModel(string Key, string Title, string ChangedKey);
