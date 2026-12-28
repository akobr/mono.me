namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationCatalogTests.AnnotationTree_Perspectives_ShowEveryPath in AnnotationCatalogTests.json: the unit of
// execution, whose creation creates its six ancestors, and the filters of the descendants of its subject and of its
// responsibility.
public sealed record AnnotationTreeModel(string UnitOfExecution, string SubjectFilter, string ResponsibilityFilter);
