namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// What a visitor dropped, in order, and how often the visitor pinged.
internal sealed record SampleState(IReadOnlyList<string> Things, int Pings);
