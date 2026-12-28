namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationCreateTests.NewAnnotation_DeletedKey_RestoresOrRecreates in AnnotationCreateTests.json: two
// subjects that are created and deleted before, of which the first, with its title, is restored and the second is created
// again.
public sealed record RestoredSubjectsModel(string Restored, string Title, string Recreated);
