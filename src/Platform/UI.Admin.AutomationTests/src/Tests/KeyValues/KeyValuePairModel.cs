namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of the tests that need one public pair: KeyValueCreateTests.KeyValues_CreateAndRead,
// KeyValueDetailTests.KeyValues_BindingSource_ChangesCopiedBinding,
// KeyValueListTests.KeyValues_SwitchProject_DropsKeySelectionAndOptIn and
// KeyValueLifecycleTests.KeyValues_DeleteFromRowMenu_RestoresFromDetail. The key that the test creates and its value.
public sealed record KeyValuePairModel(string Key, string Value);
