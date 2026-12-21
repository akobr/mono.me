using Orleans;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The context key a crumb or a grain sees, and the silo it runs on.</summary>
/// <param name="ContextKey">The key its context provider gives.</param>
/// <param name="Silo">The silo it runs on.</param>
[GenerateSerializer]
public sealed record ProbeReport(
    [property: Id(0)] string? ContextKey,
    [property: Id(1)] string Silo);
