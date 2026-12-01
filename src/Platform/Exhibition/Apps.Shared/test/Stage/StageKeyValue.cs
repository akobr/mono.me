using _42.Platform.Storyteller;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// A key/value pair of the stage as it is stored. Version starts at 1 and grows with every write that changes the pair.
public sealed record StageKeyValue(string Key, KeyValueProtection Protection, string? Value, string? ContentType, int Version);
