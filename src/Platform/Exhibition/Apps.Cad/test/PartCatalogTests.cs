namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// The table of kinds and weights is the application's, and the catalog of parts is the configuration's. The two are
// held together here: when the data set gets a new part, the table must learn what it is.
public class PartCatalogTests
{
    [Fact]
    public async Task TheTable_KnowsExactlyThePartsOfTheTenantsCatalog()
    {
        await using var host = await CadHost.StartAsync();

        var tenant = await host.TenantAsync(CadHost.AnvilLogistics);
        var catalog = tenant.GetProperty("settings").GetProperty("catalogParts").EnumerateArray().Select(part => part.GetString()!).ToList();

        catalog.ShouldNotBeEmpty();
        catalog.Order(StringComparer.Ordinal).ShouldBe(PartCatalog.Names.Order(StringComparer.Ordinal));
        catalog.ShouldAllBe(part => PartCatalog.Find(part).Kind != PartCatalog.OtherKind);
    }

    // Every kind of the table is one that the worker of the data set scans for, so the weight alone decides there.
    // The worker may scan for more (its schema also knows a cow).
    [Fact]
    public async Task TheKindsOfTheTable_AreKindsThatTheWorkerScansFor()
    {
        await using var host = await CadHost.StartAsync();

        var tenant = await host.TenantAsync(CadHost.AnvilLogistics);
        var scanned = tenant.GetProperty("settings").GetProperty("job").GetProperty("scan").GetProperty("objects").EnumerateArray().Select(kind => kind.GetString()!).ToList();

        PartCatalog.Names.Select(name => PartCatalog.Find(name).Kind).Distinct().ShouldBeSubsetOf(scanned);
    }

    [Theory]
    [InlineData("anvil-1t", "anvil", 1_000)]
    [InlineData("anvil-10t", "anvil", 10_000)]
    [InlineData("anvil-100t", "anvil", 100_000)]
    [InlineData("grand-piano", "piano", 480)]
    [InlineData("safe", "safe", 900)]
    [InlineData("dehydrated-boulder", "boulder", 2)]
    public void APartOfTheTable_HasItsKindAndItsWeight(string name, string kind, int weightKg)
    {
        PartCatalog.Find(name).ShouldBe(new Part(kind, weightKg));
    }

    // Names are exact, as the configuration writes them.
    [Theory]
    [InlineData("rubber-chicken")]
    [InlineData("ANVIL-1T")]
    [InlineData("anvil")]
    [InlineData("")]
    public void APartThatTheTableDoesNotKnow_IsLight_AndOfTheKindOther(string name)
    {
        PartCatalog.Find(name).ShouldBe(new Part("other", 1));
    }
}
