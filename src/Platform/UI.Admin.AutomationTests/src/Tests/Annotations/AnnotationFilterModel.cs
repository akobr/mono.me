namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// An annotation that a test creates, and the filter by which it finds it in the list again. It is the whole model of
// AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid and BulkCreate_DeletedKey_OffersRestore,
// AnnotationCatalogTests.AnnotationCatalog_Reload_ShowsAnnotationsCreatedElsewhere,
// AnnotationDeleteTests.AnnotationDelete_WithDescendants_UndoRestores (an execution, and the filter of its responsibility)
// and AnnotationDetailTests.AnnotationDetail_OpenFromList_ClosesBackToTheFilter, each in the JSON file of its class, and a
// part of AnnotationLabelModel.
public sealed record AnnotationFilterModel(string Key, string Filter);
