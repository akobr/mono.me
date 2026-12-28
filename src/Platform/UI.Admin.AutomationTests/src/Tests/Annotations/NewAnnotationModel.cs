namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// A new annotation, the title it gets, and a filter that lists it. The model of
// AnnotationCreateTests.NewAnnotation_Execution_CreatesMissingAncestors, whose filter names the subject of its execution,
// and of AnnotationRoleTests.AnnotationAccess_Contributor_CreatesEditsDeletes, each in the JSON file of its class.
public sealed record NewAnnotationModel(string Key, string Title, string Filter);
