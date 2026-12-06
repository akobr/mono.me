using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The queue message of parked records and the numbers of the log as CloudEvents sequences.
public class ChangeRecordParkedMessageTests
{
    private const string FirstId = "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b";
    private const string SecondId = "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6c";

    [Fact]
    public void ToJson_TryParse_RoundTrips()
    {
        var message = new ChangeRecordParkedMessage("northwind", "crm.rst.billing", [FirstId, SecondId]);

        ChangeRecordParkedMessage.TryParse(message.ToJson(), out var parsed).ShouldBeTrue();

        parsed!.Organization.ShouldBe("northwind");
        parsed.PartitionKey.ShouldBe("crm.rst.billing");
        parsed.RecordIds.ShouldBe([FirstId, SecondId]);
        parsed.Attempt.ShouldBe(0);
        parsed.ParkedAt.ShouldBeNull();
    }

    [Fact]
    public void ToJson_TryParse_KeepsTheAttemptAndWhenTheRecordsWereParked()
    {
        var parkedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, 123, TimeSpan.FromHours(1));
        var message = new ChangeRecordParkedMessage("northwind", "crm.rst.billing", [FirstId], Attempt: 4, ParkedAt: parkedAt);

        ChangeRecordParkedMessage.TryParse(message.ToJson(), out var parsed).ShouldBeTrue();

        parsed!.Attempt.ShouldBe(4);
        parsed.ParkedAt.ShouldBe(parkedAt);
        parsed.ParkedAt!.Value.Offset.ShouldBe(TimeSpan.FromHours(1));
    }

    [Fact]
    public void GetReplayDelay_GrowsWithTheAttempts_AndStaysAtTheLast()
    {
        Enumerable.Range(0, 10).Select(ChangeRecordParkedMessage.GetReplayDelay).ShouldBe(
        [
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(3),
            TimeSpan.FromHours(6),
            TimeSpan.FromHours(6),
            TimeSpan.FromHours(6),
            TimeSpan.FromHours(6),
        ]);
        Should.Throw<ArgumentOutOfRangeException>(() => ChangeRecordParkedMessage.GetReplayDelay(-1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing" }""")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing", "RecordIds": [] }""")]
    [InlineData("""{ "PartitionKey": "crm.rst.billing", "RecordIds": [ "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b" ] }""")]
    [InlineData("""{ "Organization": "northwind", "RecordIds": [ "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b" ] }""")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing", "RecordIds": [ "default.rst.billing" ] }""")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing", "RecordIds": [ "chg." ] }""")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing", "RecordIds": [ null ] }""")]
    [InlineData("""{ "Organization": "northwind", "PartitionKey": "crm.rst.billing", "RecordIds": [ "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b" ], "Attempt": -1 }""")]
    public void TryParse_NotAMessageOfRecords_IsFalse(string? json)
    {
        ChangeRecordParkedMessage.TryParse(json, out var message).ShouldBeFalse();
        message.ShouldBeNull();
    }

    [Fact]
    public void Create_SplitsManyIdsIntoMessagesInTheirOrder()
    {
        var ids = Enumerable.Range(0, ChangeRecordParkedMessage.MaxRecordIds + 3).Select(index => $"chg.{index:D32}").ToList();

        var parkedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var messages = ChangeRecordParkedMessage.Create("northwind", "crm.rst.billing", ids, parkedAt);

        messages.Select(message => message.RecordIds.Count).ShouldBe([ChangeRecordParkedMessage.MaxRecordIds, 3]);
        messages.ShouldAllBe(message => message.Attempt == 0 && message.ParkedAt == parkedAt);
        messages.SelectMany(message => message.RecordIds).ShouldBe(ids);
        messages.Select(message => ChangeRecordParkedMessage.TryParse(message.ToJson(), out var parsed) && parsed.RecordIds.Count > 0).ShouldAllBe(valid => valid);

        // far below the 64 KB of a queue message, also as Base64
        (messages[0].ToJson().Length * 4 / 3).ShouldBeLessThan(64 * 1024);
    }

    [Theory]
    [InlineData(0L, "00000000000000000000")]
    [InlineData(1L, "00000000000000000001")]
    [InlineData(1234567890L, "00000000001234567890")]
    [InlineData(long.MaxValue, "09223372036854775807")]
    public void Sequence_FormatsTwentyDigits_AndParsesThemBack(long sequence, string text)
    {
        ChangeEventSequence.Format(sequence).ShouldBe(text);
        ChangeEventSequence.TryParse(text, out var parsed).ShouldBeTrue();
        parsed.ShouldBe(sequence);
    }

    [Fact]
    public void Sequence_OrdersAsText()
    {
        var sequences = new[] { 10L, 9L, 100L, 1L };

        sequences.Select(ChangeEventSequence.Format).Order(StringComparer.Ordinal).Select(text => long.Parse(text)).ShouldBe([1L, 9L, 10L, 100L]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1.0")]
    [InlineData("000000000000000000001")]
    [InlineData("99999999999999999999")]
    public void Sequence_TryParse_RefusesWhatFormatNeverWrites(string? text)
    {
        ChangeEventSequence.TryParse(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void Sequence_Format_RefusesANegativeNumber()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ChangeEventSequence.Format(-1));
    }
}
