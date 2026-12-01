namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// One request that the fake API got: the kind of its route (a constant of FakeStoryteller), the annotation key it
// named, the status it was answered with, and whether it came with an Authorization header.
internal sealed record FakeStorytellerCall(string Route, string Key, int Status, bool HasCredential);
