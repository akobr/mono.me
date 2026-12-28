namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueDetailTests.KeyValues_ConcurrentChange_OffersReloadOrOverwrite in KeyValueDetailTests.json: the
// key and its value, the value another writer saves, the draft of this page, entered before each of the two conflicts,
// and the other writer's second value.
public sealed record KeyValueConflictModel(string Key, string Original, string Theirs, string Draft, string TheirsAgain);
