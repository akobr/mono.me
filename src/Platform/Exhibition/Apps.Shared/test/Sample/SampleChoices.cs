namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// The fixed list that the sample application publishes when a test gives it one: the things that an action takes. A
// note without a value is absent in the answer.
internal sealed record SampleChoices(IReadOnlyList<SampleThing> Things, string? Note);
