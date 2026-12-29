namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of the tests that enter a second value for a public key:
// KeyValueCreateTests.KeyValues_NewKeyExistingName_ShowsKeyError (New key refuses it),
// KeyValueDetailTests.KeyValues_UnsavedChanges_AskBeforeVersions (a draft that is discarded) and
// KeyValueLifecycleTests.KeyValues_NewKeyOverDeleted_ContinuesVersions (version 2, over the deleted key). The key, the
// value it is created with, and the value entered afterwards.
public sealed record KeyValueChangeModel(string Key, string Value, string NewValue)
{
    public string NewValue { get; } = ModelValue.Require(NewValue, NewValue != Value, "must differ from value");
}
