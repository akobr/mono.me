using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// The model of ConfigurationCreateTests.Configurations_DeleteOwn_NeedsTypedKey in ConfigurationCreateTests.json: the
// responsibility, the filter that lists only it, the document that the test stores and deletes, and a text that does not
// confirm the deletion.
public sealed record DeleteOwnModel(string Annotation, string Filter, JsonObject Document, string WrongConfirmation)
{
    public string Filter { get; } = ModelValue.Require(
        Filter,
        Filter == $"key:{Annotation}",
        "must match the annotation, or it would find nothing for another reason");
}
