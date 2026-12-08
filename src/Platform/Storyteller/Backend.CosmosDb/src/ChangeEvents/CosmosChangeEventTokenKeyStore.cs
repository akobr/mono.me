using System;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The one key of the resume tokens in the core container, shared by every instance. Concurrent first uses resolve
// through the create conflict: the losers read the winner's key, as for the signing key of Storyteller tokens.
public sealed class CosmosChangeEventTokenKeyStore : IChangeEventTokenKeyStore
{
    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly TimeProvider _timeProvider;
    private readonly JsonSerializerOptions _serializerOptions;

    public CosmosChangeEventTokenKeyStore(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        TimeProvider? timeProvider = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<byte[]?> GetAsync(CancellationToken cancellationToken = default)
    {
        var repository = _repositoryProvider.GetCore();
        var entity = await repository.Container.TryReadItemAsync(
            ChangeEventTokenKeyEntity.KeyId,
            new PartitionKey(ChangeEventTokenKeyEntity.Partition),
            stream => stream.DeserializeSystemTextJson<ChangeEventTokenKeyEntity>(_serializerOptions),
            cancellationToken: cancellationToken);

        return entity?.Key;
    }

    public async Task<bool> TryCreateAsync(byte[] key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var repository = _repositoryProvider.GetCore();
        var entity = new ChangeEventTokenKeyEntity
        {
            Id = ChangeEventTokenKeyEntity.KeyId,
            Key = key,
            CreatedAt = _timeProvider.GetUtcNow(),
        };

        try
        {
            await repository.Container.CreateItemAsync(
                entity,
                new PartitionKey(ChangeEventTokenKeyEntity.Partition),
                new ItemRequestOptions { EnableContentResponseOnWrite = false },
                cancellationToken);
            return true;
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            return false;
        }
    }
}
