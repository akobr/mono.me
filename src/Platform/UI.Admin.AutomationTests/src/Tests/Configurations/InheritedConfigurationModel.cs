namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationInheritanceTests.Configurations_Effective_MergesParentConfiguration in
// ConfigurationInheritanceTests.json: the responsibility and its unit, each with its own document. Only the responsibility
// sets shared; both set limit, and the unit's wins.
public sealed record InheritedConfigurationModel(ConfigurationModel Responsibility, ConfigurationModel Unit);
