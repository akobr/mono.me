using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// A monitor whose value the test sets, or that throws what a failed validation throws.
internal sealed class TestOptionsMonitor<TOptions> : IOptionsMonitor<TOptions>
    where TOptions : class
{
    public TestOptionsMonitor(TOptions value)
    {
        Value = value;
    }

    public TOptions Value { get; set; }

    public Exception? Failure { get; set; }

    public TOptions CurrentValue => Failure is { } failure ? throw failure : Value;

    public TOptions Get(string? name)
    {
        return CurrentValue;
    }

    public IDisposable? OnChange(Action<TOptions, string?> listener)
    {
        return null;
    }
}
