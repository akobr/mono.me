using System.Net;
using _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;
using _42.Platform.Storyteller.DbCreator;
using _42.Platform.Storyteller.DbCreator.Logic;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues;
using Azure.Security.KeyVault.Keys;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Polly;
using Testcontainers.LowkeyVault;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.IntegrationTests;

// The Cosmos DB emulator and Lowkey Vault, shared by the instances of the API that a test starts.
public sealed class PlatformFixture : IAsyncLifetime
{
    private const string Suite = "access-certificates-keyvault-integrationtests";

    private readonly CosmosTestEmulator _emulator = CosmosTestEmulator.FromEnvironment(Suite);
    private LowkeyVaultContainer? _vaultContainer;
    private Uri _vaultUri = null!;

    public async ValueTask InitializeAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        // Lowkey Vault in Docker, or a running instance named by LOWKEY_VAULT_URL, as in KeyValues.Azure.KeyVault/testint.
        var configured = Environment.GetEnvironmentVariable("LOWKEY_VAULT_URL");
        _vaultContainer = string.IsNullOrWhiteSpace(configured) ? LowkeyVaultTestContainer.Build(Suite) : null;

        await Task.WhenAll(
            _emulator.StartAsync(cancellation.Token),
            _vaultContainer?.StartAsync(cancellation.Token) ?? Task.CompletedTask);

        _vaultUri = new Uri(_vaultContainer?.GetBaseAddress() ?? configured!);

        await using var services = CreateInstance(CertificateAuthorityKind.Cosmos, "unused");
        await DeleteDatabaseAsync(services);
        await services.GetRequiredService<CoreDbStructureBuilder>().BuildAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_vaultContainer is not null)
        {
            await _vaultContainer.DisposeAsync();
        }
    }

    // The services of one instance of the API, registered as its Program does. Every instance shares the database, and
    // those with the same key name the key.
    public ServiceProvider CreateInstance(CertificateAuthorityKind kind, string keyName, Func<Func<Task>, Task>? onStore = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CosmosDb:Connection"] = _emulator.GetConnectionString(),
                ["CosmosDb:ShouldAcceptAnyCertificate"] = "True",
                ["AzureKeyVaults:default"] = _vaultUri.ToString(),
                ["KeyValues:Protection:Emulator"] = "True",
                ["MachineAuth:TrustDomain"] = "test.platform",
                ["MachineAuth:IsCertificateHeaderFromClientAllowed"] = "True",
                ["MachineAuth:Authority:Kind"] = kind.ToString(),
                ["MachineAuth:Authority:KeyVault:KeyName"] = keyName,
            })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns(Environments.Development);

        var services = new ServiceCollection()
            .AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddCosmosDbAnnotations(configuration);
        services.AddApiKeyMachineAccess();
        services.AddCertificateMachineAccess(configuration);
        services.AddCertificateAuthority(configuration, environment.Object);
        services.AddDbCreator(configuration);

        if (onStore is not null)
        {
            services.Replace(ServiceDescriptor.Singleton<ICertificateAuthorityStore>(provider =>
                new ScriptedStore(ActivatorUtilities.CreateInstance<CosmosCertificateAuthorityStore>(provider)) { OnStore = onStore }));
        }

        return services.BuildServiceProvider();
    }

    // The versions of a key in the vault, and whether each is enabled.
    public async Task<IReadOnlyDictionary<string, bool>> GetKeyVersionsAsync(string keyName)
    {
        var client = KeyVaultClients.CreateKeyClient(_vaultUri, emulator: true, isProduction: false);
        var versions = new Dictionary<string, bool>();

        await foreach (var properties in client.GetPropertiesOfKeyVersionsAsync(keyName))
        {
            versions[properties.Version] = properties.Enabled ?? true;
        }

        return versions;
    }

    // Every stored authority, whatever its kind.
    public static async Task<IReadOnlyList<CertificateAuthorityEntity>> GetStoredAuthoritiesAsync(IServiceProvider services)
    {
        using var iterator = GetCore(services).GetItemQueryIterator<CertificateAuthorityEntity>(
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey("certificates") });
        var entities = new List<CertificateAuthorityEntity>();

        while (iterator.HasMoreResults)
        {
            entities.AddRange(await iterator.ReadNextAsync());
        }

        return entities;
    }

    public static async Task DeleteAuthoritiesAsync(IServiceProvider services)
    {
        foreach (var entity in await GetStoredAuthoritiesAsync(services))
        {
            await GetCore(services).DeleteItemAsync<CertificateAuthorityEntity>(entity.Id, new PartitionKey("certificates"));
        }
    }

    private static Container GetCore(IServiceProvider services)
    {
        return services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
    }

    // Only the platform database, as in the other suites; the run starts from an empty one.
    private static async Task DeleteDatabaseAsync(IServiceProvider services)
    {
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new() { MaxRetryAttempts = 3, Delay = TimeSpan.FromSeconds(1) })
            .Build();

        await pipeline.ExecuteAsync(async cancellationToken =>
        {
            try
            {
                await services.GetRequiredService<ICosmosClientProvider>().Client.GetDatabase(CosmosConstants.DatabaseName)
                    .DeleteAsync(cancellationToken: cancellationToken);
            }
            catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
            {
                // nothing to delete
            }
        });
    }
}
