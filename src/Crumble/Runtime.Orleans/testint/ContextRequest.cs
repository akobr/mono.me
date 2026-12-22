using Orleans;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>The input of <see cref="ContextCrumbs.Enter"/>.</summary>
/// <param name="Flag">A flag to add, if any.</param>
/// <param name="Property">A value of the property <see cref="PropertyName"/> to set, if any.</param>
/// <param name="Meeting">The name of a <see cref="Rendezvous"/> to wait at before the next call, if any.</param>
/// <param name="Parties">How many calls meet there.</param>
/// <param name="LaterFlag">A flag that an awaited method adds afterwards, removing <paramref name="Flag"/>, if any.</param>
/// <param name="LaterProperty">A value that the same awaited method gives the property afterwards, if any.</param>
[GenerateSerializer]
public sealed record ContextRequest(
    [property: Id(0)] string? Flag = null,
    [property: Id(1)] string? Property = null,
    [property: Id(2)] string? Meeting = null,
    [property: Id(3)] int Parties = 0,
    [property: Id(4)] string? LaterFlag = null,
    [property: Id(5)] string? LaterProperty = null)
{
    public const string PropertyName = "tenant";
}
