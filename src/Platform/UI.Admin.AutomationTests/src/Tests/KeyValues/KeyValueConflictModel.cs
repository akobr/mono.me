namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueDetailTests.KeyValues_ConcurrentChange_OffersReloadOrOverwrite in KeyValueDetailTests.json: the
// key and its value, the value another writer saves, the draft of this page, entered before each of the two conflicts,
// and the other writer's second value.
public sealed record KeyValueConflictModel(string Key, string Original, string Theirs, string Draft, string TheirsAgain)
{
    public string Theirs { get; } = ModelValue.Require(Theirs, Theirs != Original, "must differ from original");

    public string Draft { get; } = ModelValue.Require(Draft, Draft != Original && Draft != Theirs, "must differ from original and theirs");

    public string TheirsAgain { get; } = ModelValue.Require(
        TheirsAgain,
        TheirsAgain != Theirs && TheirsAgain != Draft,
        "must differ from theirs and draft");
}
