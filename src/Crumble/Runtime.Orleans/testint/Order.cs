using Orleans;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

[GenerateSerializer]
public record Order([property: Id(0)] string Id, [property: Id(1)] int Quantity);
