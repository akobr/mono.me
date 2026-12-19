namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

// A model System.Text.Json cannot bind at all: its constructor parameter binds to no property.
public sealed class UnboundModel
{
    public UnboundModel(SampleKind kind)
    {
        Type = kind;
    }

    public SampleKind Type { get; }
}
