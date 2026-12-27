using System.Net;
using Azure;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>A host with the journal starts, also when the storage does not work, but not with wrong settings.</summary>
public class StartupTests
{
    private readonly FakeStorage _storage = new();
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger<TableJournalBootstrap> _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IEnumerable<LogLevel> Levels => _logger.Entries.Select(static entry => entry.Level);

    [Fact]
    public async Task The_table_and_the_container_are_there_before_another_service_starts()
    {
        var isLate = false;
        using var host = CreateHost(
            services => services.AddTableJournal(),
            () => isLate = !_storage.Requests.Any(static request => request.IsNewTable) || !_storage.Requests.Any(static request => request.IsNewContainer));

        await host.StartAsync(Cancellation);

        isLate.ShouldBeFalse();
        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_the_table_is_created_when_inputs_and_outputs_are_not_stored()
    {
        using var host = CreateHost(static services => services.RemoveBlobs().AddTableJournal(static settings => settings.IsFullStoreEnabled = false));

        await host.StartAsync(Cancellation);

        _storage.Requests.ShouldHaveSingleItem().IsNewTable.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_wrong_size_stops_the_host(long size)
    {
        using var host = CreateHost(services => services.AddTableJournal(settings => settings.MaxPayloadSize = size));

        var failure = await Should.ThrowAsync<OptionsValidationException>(host.StartAsync(Cancellation));

        failure.Message.ShouldContain(nameof(TableJournalSettings.MaxPayloadSize));
    }

    [Fact]
    public async Task Inputs_and_outputs_without_a_client_for_blobs_stop_the_host()
    {
        using var host = CreateHost(static services => services
            .RemoveBlobs()
            .AddTableJournal());

        var failure = await Should.ThrowAsync<InvalidOperationException>(host.StartAsync(Cancellation));

        failure.Message.ShouldContain(nameof(BlobServiceClient));
        failure.Message.ShouldContain(nameof(TableJournalSettings.IsFullStoreEnabled));
    }

    [Fact]
    public async Task A_storage_that_refuses_first_is_tried_again()
    {
        var isAllowed = false;
        _storage.OnRequest = (request, _) => Task.FromResult(isAllowed ? null : FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch"));
        using var host = CreateHost(static services => services.AddTableJournal());

        await host.StartAsync(Cancellation);

        Levels.ShouldBe([LogLevel.Warning]);
        await AdvanceUntil(() => _storage.Requests.Count >= 6);
        Levels.ShouldBe([LogLevel.Warning]);

        isAllowed = true;
        await AdvanceUntil(() => _logger.Entries.Count == 2);
        Levels.ShouldBe([LogLevel.Warning, LogLevel.Information]);
        var requests = _storage.Requests.Count;
        _time.Advance(TableJournalBootstrap.RetryLimit);
        await host.StopAsync(Cancellation);
        _storage.Requests.Count.ShouldBe(requests);
    }

    [Fact]
    public async Task A_storage_that_never_works_is_not_tried_for_ever()
    {
        _storage.OnRequest = static (request, _) => Task.FromResult<HttpResponseMessage?>(FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch"));
        using var host = CreateHost(static services => services.AddTableJournal());
        await host.StartAsync(Cancellation);

        await AdvanceUntil(() => _logger.Entries.Count == 2);

        Levels.ShouldBe([LogLevel.Warning, LogLevel.Warning]);
        _logger.Entries.ShouldAllBe(static entry => entry.Exception is RequestFailedException);
        _storage.Requests.Count(static request => request.IsNewTable).ShouldBeInRange(10, 31);
        await host.StopAsync(Cancellation);
    }

    [Fact]
    public async Task A_container_that_cannot_be_created_is_named_in_the_log()
    {
        _storage.OnRequest = static (request, _) => Task.FromResult(request.IsNewContainer ? FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch") : null);
        using var host = CreateHost(static services => services.AddTableJournal());
        await host.StartAsync(Cancellation);

        await AdvanceUntil(() => _logger.Entries.Count == 2);

        Levels.ShouldBe([LogLevel.Warning, LogLevel.Warning]);
        _logger.Entries.ShouldAllBe(static entry => entry.Text.Contains(JournalStorage.ContainerName));
        await host.StopAsync(Cancellation);
    }

    [Fact]
    public async Task A_storage_that_does_not_answer_holds_the_host_only_for_a_while()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _storage.OnRequest = async (_, cancellationToken) =>
        {
            asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        };
        using var host = CreateHost(static services => services.AddTableJournal());

        var start = host.StartAsync(Cancellation);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        start.IsCompleted.ShouldBeFalse();
        _time.Advance(TableJournalBootstrap.TryLimit);
        await start.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        Levels.ShouldBe([LogLevel.Warning]);
        await host.StopAsync(Cancellation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_can_stop_while_the_storage_is_tried_again(bool isRepeatedByTheClient)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isStarted = false;
        _storage.OnRequest = async (request, cancellationToken) =>
        {
            // One of the two is refused while the other one hangs, or the client ends the cancelled request with the failure
            // of its earlier try.
            if (!isStarted || (request.IsNewTable && !isRepeatedByTheClient))
            {
                return FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch");
            }

            if (request.IsNewTable)
            {
                return null;
            }

            if (isRepeatedByTheClient && _storage.Requests.Count(static request => request.IsNewContainer) == 2)
            {
                throw new HttpRequestException("The connection was refused.");
            }

            asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        };
        using var host = CreateHost(static services => services.AddTableJournal());
        await host.StartAsync(Cancellation);
        isStarted = true;
        _time.Advance(TableJournalBootstrap.Pause);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        await host.StopAsync(Cancellation);

        Levels.ShouldBe([LogLevel.Warning]);
    }

    [Fact]
    public async Task A_host_that_is_only_disposed_does_not_try_again()
    {
        _storage.OnRequest = static (request, _) => Task.FromResult<HttpResponseMessage?>(FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch"));
        var host = CreateHost(static services => services.AddTableJournal(), static () => throw new InvalidOperationException("another service"));
        await Should.ThrowAsync<InvalidOperationException>(host.StartAsync(Cancellation));

        host.Dispose();
        _time.Advance(TableJournalBootstrap.Pause);
        await Task.Delay(100, Cancellation);

        _storage.Requests.Count.ShouldBe(2); // the table and the container, once
    }

    [Fact]
    public async Task A_start_that_is_cancelled_is_not_a_failure_of_the_storage()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        _storage.OnRequest = async (_, cancellationToken) =>
        {
            if (_storage.Requests.Count == 1)
            {
                throw new HttpRequestException("The connection was refused.");
            }

            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        };
        using var host = CreateHost(static services => services.AddTableJournal(static settings => settings.IsFullStoreEnabled = false));

        await Should.ThrowAsync<OperationCanceledException>(host.StartAsync(stop.Token));

        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_host_that_only_reads_creates_nothing_and_has_no_journal()
    {
        using var host = CreateHost(static services => services.RemoveBlobs().AddTableJournalReader());

        await host.StartAsync(Cancellation);

        host.Services.GetService<TablesJournalReader>().ShouldNotBeNull();
        host.Services.GetService<IJournalClient>().ShouldBeNull();
        _storage.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_host_that_only_reads_gets_no_advice_about_what_it_stores()
    {
        using var host = CreateHost(static services => services.RemoveBlobs().AddTableJournalReader());
        var stored = new CrumbPayload(CrumbPayloadState.Stored, "System.String", 6);
        var run = new CrumbRecordEntity(
            default, Guid.CreateVersion7(), "crumb", "context", null, null, null, CrumbState.Completed, default, default, stored, stored);

        var failure = await Should.ThrowAsync<InvalidOperationException>(
            host.Services.GetRequiredService<TablesJournalReader>().ReadInputAsync<string>(run, Cancellation));

        failure.Message.ShouldEndWith($"needs a {nameof(BlobServiceClient)} in the services of the application.");
    }

    [Fact]
    public async Task A_client_for_blobs_that_has_a_name_is_enough_when_inputs_and_outputs_are_not_stored()
    {
        // the package Microsoft.Extensions.Azure registers a client with a name so
        using var host = CreateHost(static services => services
            .RemoveBlobs()
            .AddSingleton<BlobServiceClient>(static _ => throw new InvalidOperationException("no default client"))
            .AddTableJournal(static settings => settings.IsFullStoreEnabled = false));

        await host.StartAsync(Cancellation);

        host.Services.GetService<IJournalClient>().ShouldBeOfType<TablesJournalClient>();
        host.Services.GetService<TablesJournalReader>().ShouldNotBeNull();
        await host.StopAsync(Cancellation);
    }

    [Fact]
    public void The_journal_replaces_another_one_and_brings_what_it_needs()
    {
        using var host = CreateHost(static services => services
            .AddSingleton<IJournalClient, NoJournal>()
            .AddTableJournal(static settings => settings.IsFullStoreEnabled = false)
            .AddTableJournal(static settings => settings.MaxPayloadSize = 100));

        host.Services.GetServices<IJournalClient>().ShouldHaveSingleItem().ShouldBeOfType<TablesJournalClient>();
        host.Services.GetServices<IHostedService>().OfType<TableJournalBootstrap>().ShouldHaveSingleItem();
        host.Services.GetService<TablesJournalReader>().ShouldNotBeNull();
        var settings = host.Services.GetRequiredService<IOptions<TableJournalSettings>>().Value;
        settings.IsFullStoreEnabled.ShouldBeFalse();
        settings.MaxPayloadSize.ShouldBe(100);
    }

    /// <summary>Time goes on until something has happened. Each step waits a moment, because the tries run on other threads.</summary>
    private async Task AdvanceUntil(Func<bool> condition)
    {
        for (var step = 0; !condition(); step++)
        {
            step.ShouldBeLessThan(2000);
            _time.Advance(TableJournalBootstrap.Pause / 4);
            await Task.Delay(5, Cancellation);
        }
    }

    private IHost CreateHost(Action<IServiceCollection> configure, Action? onStart = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services
            .AddSingleton<IHostedService>(new OtherService(onStart))
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton<ILogger<TableJournalBootstrap>>(_logger)
            .AddSingleton(_storage.Tables)
            .AddSingleton(_storage.Blobs);
        configure(builder.Services);
        return builder.Build();
    }

    private sealed class OtherService(Action? onStart) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            onStart?.Invoke();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoJournal : IJournalClient
    {
        public Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context) => Task.CompletedTask;

        public Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context) => Task.CompletedTask;
    }
}
