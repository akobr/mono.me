using _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The replay of parked records over fakes (spec 424-49, section 4): the records read back and appended, the ids that are
// gone logged, and a replay that fails parked again later each time instead of thrown, so a group outlasts an outage of
// minutes or hours while its records exist; only records that expire before the next try, or a failure to park them
// again, throw (the queue then poisons the message).
public class ChangeRecordReplayerTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string PartitionKey = "crm.rst.a";
    private const string GoneId = "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b";

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Now);
    private readonly FakeChangeEventLog _log = new();
    private readonly FakeChangeRecordParking _parking = new();
    private readonly FakeChangeRecordReader _reader = new();
    private readonly CapturingLogger<ChangeRecordReplayer> _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replay_AppendsTheRecordsReadBack_AndLogsTheIdsThatAreGone()
    {
        var first = Record("default", "rst.a");
        var second = Record("default", "rst.a.b");
        _reader.Add(first, second);

        var result = await Replayer().ReplayAsync(Message([first.Id, GoneId, second.Id]), Cancellation);

        result.Replayed.ShouldBe(2);
        result.MissingIds.ShouldBe([GoneId]);
        result.ParkedAgain.ShouldBeNull();
        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([first.Id, second.Id]);
        _parking.Parked.ShouldBeEmpty();
        _logger.Entries.ShouldHaveSingleItem().Message.ShouldContain(GoneId);
    }

    [Fact]
    public async Task Replay_OfRecordsThatAreAllGone_DoesNothing()
    {
        var result = await Replayer().ReplayAsync(Message([GoneId]), Cancellation);

        result.Replayed.ShouldBe(0);
        result.MissingIds.ShouldBe([GoneId]);
        _log.Appends.ShouldBeEmpty();
        _parking.Parked.ShouldBeEmpty();
    }

    // The queue would deliver a failed message again at once, three times in a few seconds: an outage of the log (the
    // shared throughput throttled for a minute) would lose the group. It is parked again, later each time.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(5, 6)]
    [InlineData(6, 6)]
    [InlineData(20, 6)]
    public async Task Replay_ThatFails_IsParkedAgain_LaterEachTime(int attempt, int delayIndex)
    {
        var record = Record("default", "rst.a");
        _reader.Add(record);
        _log.Fail(Organization, Project, "default");
        var parkedAt = Now.AddMinutes(-1);

        var result = await Replayer().ReplayAsync(Message([record.Id], attempt, parkedAt), Cancellation);

        var (message, delay) = _parking.Messages.ShouldHaveSingleItem();
        delay.ShouldBe(ChangeRecordParkedMessage.ReplayDelays[delayIndex]);
        (message.Organization, message.PartitionKey, message.Attempt, message.ParkedAt).ShouldBe((Organization, PartitionKey, attempt + 1, parkedAt), "the time it was first parked stays");
        message.RecordIds.ShouldBe([record.Id]);
        result.ParkedAgain.ShouldBeSameAs(message);
        result.Delay.ShouldBe(delay);
        result.Replayed.ShouldBe(0);
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Message.Contains(record.Id));
    }

    [Fact]
    public async Task Replay_ThatKeepsFailing_GoesOnUntilTheRecordsExpire()
    {
        var record = Record("default", "rst.a");
        _reader.Add(record);
        _log.Fail(Organization, Project, "default");
        var message = Message([record.Id], parkedAt: Now);
        var replayer = Replayer();
        var tries = 0;

        while (true)
        {
            try
            {
                await replayer.ReplayAsync(message, Cancellation);
            }
            catch (ChangeEventProcessingException exception)
            {
                exception.Message.ShouldContain("expire before the next try");
                exception.Message.ShouldContain(record.Id);
                break;
            }

            (message, var delay) = _parking.Messages.Last();
            _time.Now += delay;
            tries++;
        }

        // the records live 168 hours: about 30 tries, the last one less than 6 hours before they expire
        tries.ShouldBeGreaterThan(20);
        (record.Time + TimeSpan.FromHours(168) - _time.Now).ShouldBeLessThanOrEqualTo(ChangeRecordParkedMessage.ReplayDelays[^1]);
        _parking.Messages.Count.ShouldBe(tries);
    }

    // Records of two views share a partition: the view that was appended is not parked again.
    [Fact]
    public async Task Replay_ParksAgainOnlyTheRecordsOfTheViewsThatFailed()
    {
        var failing = Record("default", "rst.a");
        var fine = Record("staging", "rst.a");
        var failingToo = Record("default", "rst.a.b");
        _reader.Add(failing, fine, failingToo);
        _log.Fail(Organization, Project, "default");

        var result = await Replayer().ReplayAsync(Message([failing.Id, fine.Id, failingToo.Id]), Cancellation);

        result.Replayed.ShouldBe(1);
        _log.Sequences(Organization, Project, "staging").ShouldBe([1L]);
        _parking.Messages.ShouldHaveSingleItem().Message.RecordIds.ShouldBe([failing.Id, failingToo.Id]);
    }

    [Fact]
    public async Task Replay_AReadThatFails_ParksEveryIdAgain()
    {
        var record = Record("default", "rst.a");
        _reader.Add(record);
        _reader.FailuresLeft = 1;

        var result = await Replayer().ReplayAsync(Message([record.Id, GoneId], parkedAt: Now.AddHours(-1)), Cancellation);

        result.ParkedAgain!.RecordIds.ShouldBe([record.Id, GoneId]);
        result.ParkedAgain.Attempt.ShouldBe(1);
        _log.Appends.ShouldBeEmpty();
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Exception is InvalidOperationException);

        // the next replay reads them
        var next = await Replayer().ReplayAsync(result.ParkedAgain, Cancellation);
        next.Replayed.ShouldBe(1);
        next.MissingIds.ShouldBe([GoneId]);
    }

    // Without a read, the records are older than the time they were first parked: their life ends at the latest
    // RecordRetentionHours after it.
    [Fact]
    public async Task Replay_AReadThatFails_AfterTheRecordsMustHaveExpired_Throws()
    {
        _reader.FailuresLeft = 1;
        var parkedAt = Now - TimeSpan.FromHours(168) + TimeSpan.FromMinutes(1);

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Replayer().ReplayAsync(Message([GoneId], attempt: 9, parkedAt), Cancellation));

        exception.InnerException.ShouldBeOfType<InvalidOperationException>();
        _parking.Parked.ShouldBeEmpty();
    }

    [Fact]
    public async Task Replay_AFailureToParkAgain_Throws_SoTheQueueRetriesTheMessage()
    {
        var record = Record("default", "rst.a");
        _reader.Add(record);
        _log.Fail(Organization, Project, "default");
        _parking.Fails = true;

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => Replayer().ReplayAsync(Message([record.Id]), Cancellation));

        exception.Message.ShouldContain("parking queue");
    }

    private static ChangeRecordParkedMessage Message(IReadOnlyList<string> ids, int attempt = 0, DateTimeOffset? parkedAt = null)
    {
        return new ChangeRecordParkedMessage(Organization, PartitionKey, ids, attempt, parkedAt ?? Now);
    }

    private static ChangeRecord Record(string view, string key)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(Now.AddMinutes(-1)),
            Organization = Organization,
            PartitionKey = PartitionKey,
            Project = Project,
            View = view,
            Time = Now.AddMinutes(-1),
            Changes = [ChangeEntry.ForAnnotation(key, ChangeOperations.Updated)],
        };
    }

    private ChangeRecordReplayer Replayer()
    {
        var options = Options.Create(new ChangeEventsOptions { Enabled = true, RecordRetentionHours = 168 });
        var processor = new ChangeRecordProcessor(_log, _parking, timeProvider: _time) { RetryDelay = TimeSpan.Zero };
        return new ChangeRecordReplayer(_reader, processor, _parking, options, _time, _logger);
    }
}
