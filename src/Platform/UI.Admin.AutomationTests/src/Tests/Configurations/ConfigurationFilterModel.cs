namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of the tests that follow one configuration through the pages: the responsibility (or the unit) that the test
// creates, and the list's filter, which the pages keep in ?q=. The tests are
// ConfigurationCreateTests.Configurations_NewDialog_OffersOnlyKeysWithoutConfiguration,
// ConfigurationInheritanceTests.Configurations_BreadcrumbAndLineage_OpenParent,
// ConfigurationNavigationTests.Configurations_Tabs_KeepFilterAndCloseToList and
// ConfigurationNavigationTests.Configurations_Section_ReopensLastConfiguration.
public sealed record ConfigurationFilterModel(string Annotation, string Filter);
