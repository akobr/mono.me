namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// The result of a drop, with what the action saw of its context. Seats is absent for a tenant without seats.
internal sealed record SampleDrop(string Thing, int? Seats, string Color, string Department);
