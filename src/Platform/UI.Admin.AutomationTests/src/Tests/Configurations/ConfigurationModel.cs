using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// An annotation and its own configuration. It is the whole model of three tests that create the responsibility and store the
// document: ConfigurationBindingTests.Configurations_Resolved_RevealShowsEvaluatedBindings,
// ConfigurationCreateTests.Configurations_SetDocument_EffectiveShowsIt and
// ConfigurationRoleTests.Configurations_Contributor_EditsWithoutSecrets. And it is a part of the models of the tests with a
// unit and its responsibility.
public sealed record ConfigurationModel(string Annotation, JsonObject Document);
