using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

public class CosmosCertificateAuthorityStore : ICertificateAuthorityStore
{
    private const string Partition = "certificates";
    private const string ActiveIdPrefix = "cau.";

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;

    public CosmosCertificateAuthorityStore(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
    }

    public async Task<byte[]?> GetActivePkcs12Async()
    {
        var record = await GetActiveRecordAsync(CertificateAuthorityKind.Cosmos);
        return record?.Pkcs12Data;
    }

    public async Task StorePkcs12Async(byte[] pkcs12, string version)
    {
        var repository = _repositoryProvider.GetCore();
        var partitionKey = new PartitionKey(Partition);

        using var cert = X509CertificateLoader.LoadPkcs12(pkcs12, null);

        var entity = new CertificateAuthorityEntity
        {
            Id = $"{ActiveIdPrefix}{version}",
            CertificateData = cert.RawData,
            Pkcs12Data = pkcs12,
            Version = version,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            IsActive = true,
        };

        try
        {
            await repository.Container.CreateItemAsync(entity, partitionKey);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            // Another instance already stored the CA — that's fine.
        }
    }

    public async Task<CertificateAuthorityRecord?> GetActiveRecordAsync(CertificateAuthorityKind kind)
    {
        var entities = await ReadNewestFirstAsync();

        return entities
            .Where(entity => entity.IsActive)
            .Select(ToRecord)
            .FirstOrDefault(record => record.BelongsTo(kind));
    }

    public async Task StoreCertificateAsync(byte[] certificateData, string version, string? keyVaultKeyIdentifier)
    {
        var repository = _repositoryProvider.GetCore();
        var partitionKey = new PartitionKey(Partition);

        using var cert = X509CertificateLoader.LoadCertificate(certificateData);

        var entity = new CertificateAuthorityEntity
        {
            Id = $"{ActiveIdPrefix}{version}",
            CertificateData = certificateData,
            Pkcs12Data = null,
            KeyVaultKeyIdentifier = keyVaultKeyIdentifier,
            Version = version,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            IsActive = true,
        };

        try
        {
            await repository.Container.CreateItemAsync(entity, partitionKey);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            // Another instance already stored the CA — that's fine.
        }
    }

    public async Task<IReadOnlyList<X509Certificate2>> GetAllCertificatesAsync(CertificateAuthorityKind kind)
    {
        var entities = await ReadNewestFirstAsync();
        var certificates = new List<X509Certificate2>();

        foreach (var record in entities.Select(ToRecord).Where(record => record.BelongsTo(kind)))
        {
            var cert = X509CertificateLoader.LoadCertificate(record.CertificateData);

            if (cert.NotAfter.ToUniversalTime() > DateTime.UtcNow)
            {
                certificates.Add(cert);
            }
            else
            {
                cert.Dispose();
            }
        }

        return certificates;
    }

    private static CertificateAuthorityRecord ToRecord(CertificateAuthorityEntity entity)
    {
        return new CertificateAuthorityRecord(
            entity.CertificateData,
            entity.Pkcs12Data,
            entity.KeyVaultKeyIdentifier,
            entity.Version);
    }

    // The partition holds one authority per generation, a handful of documents, so the kind is filtered here
    // and no query depends on how a missing value is stored.
    private async Task<IReadOnlyList<CertificateAuthorityEntity>> ReadNewestFirstAsync()
    {
        var repository = _repositoryProvider.GetCore();
        var query = new QueryDefinition("SELECT * FROM c ORDER BY c.CreatedAt DESC");
        using var iterator = repository.Container.GetItemQueryIterator<CertificateAuthorityEntity>(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(Partition) });

        var entities = new List<CertificateAuthorityEntity>();

        while (iterator.HasMoreResults)
        {
            entities.AddRange(await iterator.ReadNextAsync());
        }

        return entities;
    }
}
