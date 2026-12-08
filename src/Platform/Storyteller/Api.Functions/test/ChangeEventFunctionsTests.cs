using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The source of the change events (spec 424-49, sections 4 and 6): the change-feed trigger reads only the change records
// (by RecordKind and by the id prefix), skips one that cannot be read, and appends them also while the feature is off; a
// failing view is parked and only a failure to park fails the batch; the replay reads parked records back, drops a
// message that is not valid, parks a failing replay again with a delay instead of failing at once, and fails only when
// that fails, so the queue retries; the poison function logs the ids and the message. A mapped exception would be
// swallowed by the exception middleware in a non-HTTP invocation, so it reaches the host wrapped.
public class ChangeEventFunctionsTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string PartitionKey = "crm.rst.billing";

    private static readonly DateTimeOffset Time = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions StoredJson = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly RecordingLog _log = new();
    private readonly RecordingParking _parking = new();
    private readonly RecordingReader _reader = new();
    private readonly CapturingLogger<ChangeEventFunctions> _logger = new();
    private readonly CapturingLogger<ChangeRecordReplayer> _replayLogger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProcessChangeRecords_ReadsOnlyTheChangeRecords()
    {
        var record = Record("rst.billing");
        var documents = Documents(
            Stored(record),
            """{ "id": "default.rst.billing", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "AnnotationType": "Responsibility" }""",
            """{ "id": "chg.rst.billing", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "ViewName": "chg", "AnnotationType": "Responsibility" }""",
            """{ "id": "kv.db.password", "RecordKind": "change", "Organization": "northwind", "PartitionKey": "crm.kv.default" }""",
            """{ "id": "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "RecordKind": "event-segment", "Organization": "northwind" }""");

        await Functions().ProcessChangeRecords(documents, Cancellation);

        var append = _log.Appends.ShouldHaveSingleItem();
        append.View.ShouldBe("northwind/crm/default");
        append.RecordIds.ShouldBe([record.Id]);
    }

    [Fact]
    public async Task ProcessChangeRecords_WithoutRecords_AppendsNothing()
    {
        await Functions().ProcessChangeRecords(Documents("""{ "id": "default.rst.billing", "Organization": "northwind" }"""), Cancellation);

        _log.Appends.ShouldBeEmpty();
        _logger.Entries.ShouldBeEmpty();
    }

    // There are records only from instances that ran with the feature on: a trigger of the old settings, while the
    // instances of a switch overlap, appends what the new ones wrote (switching on), and the last records of a switch-off
    // reach their logs too. The deliveries have their own switch.
    [Fact]
    public async Task ProcessChangeRecords_WhileTheFeatureIsOff_StillAppendsTheRecords()
    {
        var billing = Record("rst.billing");
        var payroll = Record("rst.payroll");
        var documents = Documents(Stored(billing), Stored(payroll), """{ "id": "default.rst.billing" }""");

        await Functions(enabled: false).ProcessChangeRecords(documents, Cancellation);

        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([billing.Id, payroll.Id], ignoreOrder: true);
        _logger.Entries.ShouldBeEmpty();

        await Functions(enabled: false).ProcessChangeRecords(Documents("""{ "id": "default.rst.billing" }"""), Cancellation);
        _log.Appends.Count.ShouldBe(1, "the other writes of the container are no news");
    }

    [Fact]
    public async Task ProcessChangeRecords_ARecordThatCannotBeRead_IsLoggedAndSkipped()
    {
        var fine = Record("rst.billing");
        const string broken = """{ "id": "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "RecordKind": "change", "Organization": "northwind", "Changes": "not a list" }""";

        await Functions().ProcessChangeRecords(Documents(broken, Stored(fine)), Cancellation);

        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([fine.Id]);
        var error = _logger.Entries.ShouldHaveSingleItem();
        error.Level.ShouldBe(LogLevel.Error);
        error.Message.ShouldContain("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
    }

    // A record that throws while it is read (a null time, which the serializer reads into a required string) is skipped:
    // a batch that throws is read again forever and holds back the feed of its whole lease.
    [Fact]
    public async Task ProcessChangeRecords_ARecordWithoutItsTime_IsLoggedAndSkipped()
    {
        var fine = Record("rst.billing");
        const string broken = """{ "id": "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "RecordKind": "change", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "Project": "crm", "View": "default", "Time": null, "Changes": [], "ttl": 60 }""";

        await Functions().ProcessChangeRecords(Documents(broken, Stored(fine)), Cancellation);

        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([fine.Id]);
        _logger.Entries.ShouldHaveSingleItem().Message.ShouldContain("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
    }

    [Fact]
    public async Task ProcessChangeRecords_AViewThatKeepsFailing_IsParked_AndTheBatchSucceeds()
    {
        var record = Record("rst.billing");
        _log.Failure = new InvalidOperationException("The log is not available.");

        await Functions().ProcessChangeRecords(Documents(Stored(record)), Cancellation);

        var (parked, delay) = _parking.Parked.ShouldHaveSingleItem();
        (parked.Organization, parked.PartitionKey, parked.Attempt).ShouldBe((Organization, PartitionKey, 0));
        parked.RecordIds.ShouldBe([record.Id]);
        delay.ShouldBe(ChangeRecordParkedMessage.ReplayDelays[0]);
    }

    // The exception middleware would complete the invocation for a StorytellerException; the processor's own
    // exception is none, so the host reads the batch again.
    [Fact]
    public async Task ProcessChangeRecords_AFailureToPark_FailsTheBatch()
    {
        _log.Failure = new InvalidOperationException("The log is not available.");
        _parking.Failure = new ServiceUnavailableException("The queue is throttled.", ErrorCodes.KeyEncryptionUnavailable);

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Functions().ProcessChangeRecords(Documents(Stored(Record("rst.billing"))), Cancellation));

        exception.ShouldNotBeAssignableTo<StorytellerException>();
        exception.InnerException.ShouldBeOfType<ServiceUnavailableException>();
        await ShouldFailTheInvocationAsync(exception);
    }

    [Fact]
    public async Task ReplayChangeRecords_ReadsTheParkedRecordsBack_AndAppendsThem()
    {
        var first = Record("rst.billing");
        var second = Record("rst.billing");
        _reader.Result = new ChangeRecordReadResult([first, second], ["chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b"]);
        var message = new ChangeRecordParkedMessage(Organization, PartitionKey, [first.Id, "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", second.Id]);

        await Functions().ReplayChangeRecords(message.ToJson(), Cancellation);

        var call = _reader.Calls.ShouldHaveSingleItem();
        (call.Organization, call.PartitionKey).ShouldBe((Organization, PartitionKey));
        call.RecordIds.ShouldBe(message.RecordIds);
        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([first.Id, second.Id]);
        var error = _replayLogger.Entries.ShouldHaveSingleItem();
        error.Level.ShouldBe(LogLevel.Error);
        error.Message.ShouldContain("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
        _parking.Parked.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"Organization":"northwind"}""")]
    [InlineData("""{"Organization":"northwind","PartitionKey":"crm.rst.billing","RecordIds":["default.rst.billing"]}""")]
    public async Task ReplayChangeRecords_DropsAMessageThatIsNotValid(string message)
    {
        await Functions().ReplayChangeRecords(message, Cancellation);

        _reader.Calls.ShouldBeEmpty();
        _log.Appends.ShouldBeEmpty();
        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Error);
    }

    [Fact]
    public async Task ReplayChangeRecords_OfRecordsThatAreAllGone_AppendsNothing()
    {
        _reader.Result = new ChangeRecordReadResult([], ["chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b"]);

        await Functions().ReplayChangeRecords(new ChangeRecordParkedMessage(Organization, PartitionKey, ["chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b"]).ToJson(), Cancellation);

        _log.Appends.ShouldBeEmpty();
        _replayLogger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Error);
    }

    // The queue would deliver a failed message again at once and poison it within seconds: a replay that fails parks its
    // records again with a delay and completes the message.
    [Fact]
    public async Task ReplayChangeRecords_ThatFails_IsParkedAgainLater_AndCompletes()
    {
        var record = Record("rst.billing");
        _reader.Result = new ChangeRecordReadResult([record], []);
        _log.Failure = new InvalidOperationException("The log is not available.");

        await Functions().ReplayChangeRecords(new ChangeRecordParkedMessage(Organization, PartitionKey, [record.Id], ParkedAt: Time).ToJson(), Cancellation);

        var (parked, delay) = _parking.Parked.ShouldHaveSingleItem();
        parked.RecordIds.ShouldBe([record.Id]);
        parked.Attempt.ShouldBe(1);
        parked.ParkedAt.ShouldBe(Time);
        delay.ShouldBe(ChangeRecordParkedMessage.ReplayDelays[1]);

        // a read that fails is parked again too, the mapped exception of the container included
        _reader.Failure = new ServiceUnavailableException("The container is throttled.", ErrorCodes.KeyEncryptionUnavailable, TimeSpan.FromSeconds(1));
        await Functions().ReplayChangeRecords(parked.ToJson(), Cancellation);
        _parking.Parked.Count.ShouldBe(2);
        _parking.Parked[1].Message.Attempt.ShouldBe(2);
    }

    // Only when the records are parked again can the message be completed: otherwise the queue must deliver it again.
    [Fact]
    public async Task ReplayChangeRecords_AFailureToParkAgain_ReachesTheHostWrapped()
    {
        var record = Record("rst.billing");
        _reader.Result = new ChangeRecordReadResult([record], []);
        _log.Failure = new InvalidOperationException("The log is not available.");
        _parking.Failure = new ServiceUnavailableException("The queue is throttled.", ErrorCodes.KeyEncryptionUnavailable, TimeSpan.FromSeconds(1));

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Functions().ReplayChangeRecords(new ChangeRecordParkedMessage(Organization, PartitionKey, [record.Id], ParkedAt: Time).ToJson(), Cancellation));

        exception.ShouldNotBeAssignableTo<StorytellerException>();
        exception.InnerException.ShouldBeSameAs(_parking.Failure);
        await ShouldFailTheInvocationAsync(exception);

        // unwrapped, the middleware would have completed the message
        using var services = new ServiceCollection().BuildServiceProvider();
        await new ExceptionHandlingMiddleware(NullLogger<ExceptionHandlingMiddleware>.Instance)
            .Invoke(FunctionTestDoubles.CreateNonHttp(services), _ => throw _parking.Failure);
    }

    // Records that expire before the next try are given up: the queue retries the message and then poisons it.
    [Fact]
    public async Task ReplayChangeRecords_OfRecordsThatExpireBeforeTheNextTry_Fails()
    {
        var record = Record("rst.billing");
        _reader.Result = new ChangeRecordReadResult([record], []);
        _log.Failure = new InvalidOperationException("The log is not available.");
        var message = new ChangeRecordParkedMessage(Organization, PartitionKey, [record.Id], Attempt: 12, ParkedAt: Time);

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Functions(now: Time + TimeSpan.FromHours(167)).ReplayChangeRecords(message.ToJson(), Cancellation));

        exception.Message.ShouldContain("expire before the next try");
        _parking.Parked.ShouldBeEmpty();
        await ShouldFailTheInvocationAsync(exception);
    }

    [Fact]
    public void AbandonChangeRecords_LogsTheIds()
    {
        var functions = Functions();

        functions.AbandonChangeRecords(new ChangeRecordParkedMessage(Organization, PartitionKey, ["chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6c"]).ToJson());
        functions.AbandonChangeRecords("{");

        var entries = _logger.Entries.ToList();
        entries.Count.ShouldBe(2);
        entries.ShouldAllBe(entry => entry.Level == LogLevel.Error);
        entries[0].Message.ShouldContain("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b, chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6c");
        entries[0].Message.ShouldContain($"{Organization}/{PartitionKey}");
        entries[0].Message.ShouldContain("change-records-parked", Case.Sensitive, "the message can be put back by hand");
        entries[0].Message.ShouldContain("\"RecordIds\"");
        entries[1].Message.ShouldContain("{");
    }

    [Fact]
    public void TheTrigger_ReadsTheFeedOfOrganizations_WithTheLeasesOfItsOwnPrefix()
    {
        var method = typeof(ChangeEventFunctions).GetMethod(nameof(ChangeEventFunctions.ProcessChangeRecords))!;
        var trigger = method.GetParameters().Select(parameter => parameter.GetCustomAttribute<CosmosDBTriggerAttribute>()).OfType<CosmosDBTriggerAttribute>().ShouldHaveSingleItem();

        trigger.DatabaseName.ShouldBe("42.Platform.2S");
        trigger.ContainerName.ShouldBe("organizations");
        trigger.Connection.ShouldBe("CosmosDbChanges");
        trigger.LeaseContainerName.ShouldBe("leases");
        trigger.LeaseContainerPrefix.ShouldBe("change-events.");
        trigger.CreateLeaseContainerIfNotExists.ShouldBeFalse("only DbCreator creates containers");
        trigger.MaxItemsPerInvocation.ShouldBe(100);
        trigger.FeedPollDelay.ShouldBe(2000);
        method.GetParameters()[0].ParameterType.ShouldBe(typeof(IReadOnlyList<JsonElement>));

        var retry = method.GetCustomAttribute<ExponentialBackoffRetryAttribute>().ShouldNotBeNull();
        retry.MaximumInterval.ShouldBe("00:01:00");
        retry.MaxRetryCount.ShouldBe(-1, "a batch is never skipped: its records would be lost");
    }

    [Theory]
    [InlineData(nameof(ChangeEventFunctions.ReplayChangeRecords), "change-records-parked")]
    [InlineData(nameof(ChangeEventFunctions.AbandonChangeRecords), "change-records-parked-poison")]
    public void TheReplay_ListensToTheQueueOfTheParkedRecords(string function, string queue)
    {
        typeof(ChangeEventFunctions).GetMethod(function)!
            .GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<QueueTriggerAttribute>())
            .OfType<QueueTriggerAttribute>()
            .ShouldHaveSingleItem()
            .QueueName.ShouldBe(queue);
    }

    // A queue or trigger invocation that fails with it is failed, so the runtime delivers it again.
    private static async Task ShouldFailTheInvocationAsync(Exception exception)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var middleware = new ExceptionHandlingMiddleware(NullLogger<ExceptionHandlingMiddleware>.Instance);

        await Should.ThrowAsync<ChangeEventProcessingException>(() => middleware.Invoke(FunctionTestDoubles.CreateNonHttp(services), _ => throw exception));
    }

    private static ChangeRecord Record(string key, string view = "default")
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(Time),
            Organization = Organization,
            PartitionKey = PartitionKey,
            Project = Project,
            View = view,
            Time = Time,
            Changes = [ChangeEntry.ForAnnotation(key, ChangeOperations.Updated)],
        };
    }

    // The record as Cosmos DB stores it and the change feed hands it over.
    private static string Stored(ChangeRecord record)
    {
        return JsonSerializer.Serialize(ChangeRecordEntity.FromRecord(record, PartitionKey, timeToLiveInSeconds: 3_600), StoredJson);
    }

    private static IReadOnlyList<JsonElement> Documents(params string[] documents)
    {
        return documents.Select(document => JsonDocument.Parse(document).RootElement.Clone()).ToList();
    }

    private ChangeEventFunctions Functions(bool enabled = true, DateTimeOffset? now = null)
    {
        var time = new FixedTimeProvider(now ?? Time.AddMinutes(1));
        var options = Options.Create(new ChangeEventsOptions { Enabled = enabled });
        var processor = new ChangeRecordProcessor(_log, _parking, logger: NullLogger<ChangeRecordProcessor>.Instance, timeProvider: time);
        var replayer = new ChangeRecordReplayer(_reader, processor, _parking, options, time, _replayLogger);
        return new ChangeEventFunctions(processor, replayer, _logger);
    }

    // Appends in memory; Failure fails every append.
    private sealed class RecordingLog : IChangeEventLog
    {
        public ConcurrentQueue<(string View, IReadOnlyList<string> RecordIds)> Appends { get; } = new();

        public Exception? Failure { get; set; }

        public Task<ChangeEventAppendResult> AppendAsync(string organization, string project, string view, IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Appends.Enqueue(($"{organization}/{project}/{view}", records.Select(record => record.Id).ToList()));
            return Task.FromResult(new ChangeEventAppendResult { Ranges = [], Head = records.Count, AppendedRecords = records.Count });
        }

        public Task<ChangeEventHead> GetHeadAsync(string organization, string project, string view, string? consistencyToken = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ChangeEventLogPage> ReadAsync(string organization, string project, string view, long after, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ChangeEventLogPage> ReadRangeAsync(string organization, string project, string view, long after, long through, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingParking : IChangeRecordParking
    {
        public List<(ChangeRecordParkedMessage Message, TimeSpan Delay)> Parked { get; } = [];

        public Exception? Failure { get; set; }

        public Task ParkAsync(ChangeRecordParkedMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Parked.Add((message, delay));
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingReader : IChangeRecordReader
    {
        public List<(string Organization, string PartitionKey, IReadOnlyList<string> RecordIds)> Calls { get; } = [];

        public ChangeRecordReadResult Result { get; set; } = new([], []);

        public Exception? Failure { get; set; }

        public Task<ChangeRecordReadResult> ReadAsync(string organization, string partitionKey, IReadOnlyList<string> recordIds, CancellationToken cancellationToken = default)
        {
            Calls.Add((organization, partitionKey, recordIds));

            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(Result);
        }
    }
}
