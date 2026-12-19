namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

// A model as a test declares it: an immutable record with required constructor parameters and an optional one.
public sealed record SampleModel(SampleKind Kind, string Title, int Count, string? Note = null);
