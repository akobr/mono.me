namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The name of a view that nobody wrote to, which a test only opens. The model of
// AnnotationCatalogTests.AnnotationCatalog_EmptyView_OffersCreateActions and of
// AnnotationRoleTests.AnnotationAccess_Reader_HasNoCreateActions, each in the JSON file of its class.
public sealed record EmptyViewModel(string View);
