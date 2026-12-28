using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationEditTests.Configurations_UnsavedChanges_AskBeforeLeaving in ConfigurationEditTests.json: the
// responsibility, the filter its configuration opens with, its stored document, the draft that Revert drops (each of its
// members is a change), and the one that Discard drops, typed as YAML.
public sealed record UnsavedChangesModel(string Annotation, string Filter, JsonObject Stored, JsonObject Draft, JsonObject Discarded);
