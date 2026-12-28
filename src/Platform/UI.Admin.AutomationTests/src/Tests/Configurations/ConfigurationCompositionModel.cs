namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationInheritanceTests.Configurations_Composition_ShowsStepOfEachLine in
// ConfigurationInheritanceTests.json: the responsibility and its unit with their documents, as in
// InheritedConfigurationModel, and the list's filter, which the link of the responsibility's step keeps.
public sealed record ConfigurationCompositionModel(ConfigurationModel Responsibility, ConfigurationModel Unit, string Filter);
