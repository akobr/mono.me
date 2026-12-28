namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of the tests with two public pairs:
// KeyValueLifecycleTests.KeyValues_DeletePermanentlyAndPurge_RemoveForGood (the first is deleted permanently, the
// second deleted and purged) and KeyValues_BulkDeleteAndRestore_ReturnsKeys (both are deleted and restored together).
public sealed record KeyValueTwoPairsModel(KeyValueEntry First, KeyValueEntry Second);
