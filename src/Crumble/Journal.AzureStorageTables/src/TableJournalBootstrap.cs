using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Creates the table and the container of the journal before the other services of the host start, so before a silo runs its
/// first crumb. When this fails, the host starts all the same, and it is tried again for some time.
/// </summary>
internal sealed class TableJournalBootstrap(
    TableServiceClient tables,
    IOptions<TableJournalSettings> settings,
    ILogger<TableJournalBootstrap> logger,
    BlobServiceClient? blobs = null,
    TimeProvider? timeProvider = null) : IHostedLifecycleService, IDisposable
{
    /// <summary>How long one try can take, and so the longest time that the host waits.</summary>
    internal static readonly TimeSpan TryLimit = TimeSpan.FromSeconds(30);

    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long it is tried again. The role of a new application can need ten minutes until it works, and the name of a
    /// deleted table is free only after about one.
    /// </summary>
    internal static readonly TimeSpan RetryLimit = TimeSpan.FromMinutes(15);

    private readonly CancellationTokenSource _stopping = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private Task _retries = Task.CompletedTask;

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        if (settings.Value.IsFullStoreEnabled && blobs is null)
        {
            throw new InvalidOperationException(JournalStorage.MissingBlobClient);
        }

        var failure = await TryCreateAsync(cancellationToken);

        if (failure is not null)
        {
            logger.LogWarning(
                failure,
                "The journal could not create its table '{Table}', or the container '{Container}' when it stores inputs and outputs. Nothing is recorded while they are missing. If they exist, for example because the application has no right to create them, everything works. It is tried again every {Pause} for {RetryLimit}.",
                JournalStorage.TableName,
                JournalStorage.ContainerName,
                Pause,
                RetryLimit);
            _retries = RetryAsync(_stopping.Token);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        await _retries;
    }

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose() => _stopping.Dispose();

    private async Task RetryAsync(CancellationToken stopping)
    {
        var start = _time.GetTimestamp();

        try
        {
            while (_time.GetElapsedTime(start) < RetryLimit)
            {
                await Task.Delay(Pause, _time, stopping);

                if (await TryCreateAsync(stopping) is null)
                {
                    logger.LogInformation("The table '{Table}' of the journal is there now, with all it needs.", JournalStorage.TableName);
                    return;
                }
            }

            logger.LogWarning("The journal has stopped trying to create its table '{Table}'.", JournalStorage.TableName);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // the host stops
        }
    }

    /// <returns>Why it failed, or <see langword="null"/> when everything is there.</returns>
    private async Task<Exception?> TryCreateAsync(CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(TryLimit, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);

        try
        {
            await Task.WhenAll(CreateTableAsync(either.Token), CreateContainerAsync(either.Token));
            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return exception;
        }
    }

    private async Task CreateTableAsync(CancellationToken cancellationToken)
    {
        await tables.GetTableClient(JournalStorage.TableName).CreateIfNotExistsAsync(cancellationToken);
    }

    private async Task CreateContainerAsync(CancellationToken cancellationToken)
    {
        if (settings.Value.IsFullStoreEnabled)
        {
            await blobs!
                .GetBlobContainerClient(JournalStorage.ContainerName)
                .CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        }
    }
}
