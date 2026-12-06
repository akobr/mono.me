namespace _42.Platform.Storyteller.Backend.AzureStorage.IntegrationTests;

// One Azurite for every test class of the suite.
[CollectionDefinition(Name)]
public sealed class AzuriteCollection : ICollectionFixture<AzuriteFixture>
{
    public const string Name = "Azurite";
}
