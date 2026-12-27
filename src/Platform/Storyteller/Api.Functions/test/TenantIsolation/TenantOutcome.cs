namespace _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;

// The answer of one request: its status code, what it reached past the gate, and whether the function ran at all or a
// middleware answered for it.
internal sealed record TenantOutcome(int Status, IReadOnlyList<TripwireCall> Reached, string? Detail = null, bool HandlerRan = true)
{
    // The whole body of a client error (Detail is its start), and what the function or the middlewares answered.
    public string? Body { get; init; }

    public object? Answer { get; init; }

    public bool IsRefused => Status is 401 or 403;

    public override string ToString()
    {
        var answer = Detail is null ? $"{Status}" : $"{Status} {Detail}";
        return Reached.Count == 0 ? answer : $"{answer}, reached {string.Join("; ", Reached)}";
    }
}
