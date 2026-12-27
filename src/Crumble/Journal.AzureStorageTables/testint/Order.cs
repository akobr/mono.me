using Orleans;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

[GenerateSerializer]
public record Order([property: Id(0)] string Id, [property: Id(1)] List<int> Items);
