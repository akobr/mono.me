#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The change records among the documents of the change feed (no emulator starts, none is wiped): a record as Cosmos DB
// stores it, with its system properties, is read whole; every other item of the container, also one of a view named
// "chg", is skipped; a record that cannot be read is reported and left out.
public class ChangeRecordDocumentsTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 6, 10, 15, 30, 123, TimeSpan.Zero);

    [Fact]
    public void Read_TakesOnlyTheChangeRecords_InTheirOrder()
    {
        var first = Record(
            ChangeEntry.ForAnnotation("unt.billing.nightly", ChangeOperations.Deleted, ChangeCause.Cascade, "del-1"),
            ChangeEntry.ForConfiguration("unt.billing.nightly", ChangeOperations.Deleted, ChangeCause.Cascade, deletionId: "del-1"));
        var second = Record(ChangeEntry.ForKeyValue("db.password", ChangeOperations.Updated, 3, KeyValueProtection.Standard)) with
        {
            Actor = new ChangeActor { Kind = AuditActorKind.Machine, Id = "machine-1", Via = "mcp", ViaClient = "vscode" },
            Origin = ChangeOrigin.Template("unt"),
        };
        var documents = Documents(
            Stored(first),
            """{ "id": "default.rst.billing", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "AnnotationType": "Responsibility" }""",
            """{ "id": "chg.rst.billing", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "ViewName": "chg", "AnnotationType": "Responsibility" }""",
            """{ "id": "kv.db.password", "RecordKind": "change", "Organization": "northwind", "PartitionKey": "crm.kv.default" }""",
            Stored(second));

        var records = ChangeRecordDocuments.Read(documents, (id, exception) => throw new InvalidOperationException($"{id} was not read", exception));

        records.Should().HaveCount(2);
        records[0].Should().BeEquivalentTo(first);
        records[1].Should().BeEquivalentTo(second);
        records[0].Time.Should().Be(Time);
    }

    [Fact]
    public void Read_ARecordThatCannotBeRead_IsReportedAndLeftOut()
    {
        var fine = Record(ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated));
        var broken = """{ "id": "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "RecordKind": "change", "Organization": "northwind", "Changes": "not a list" }""";
        var unreadable = new List<string?>();

        var records = ChangeRecordDocuments.Read(Documents(broken, Stored(fine)), (id, _) => unreadable.Add(id));

        records.Should().ContainSingle().Which.Id.Should().Be(fine.Id);
        unreadable.Should().Equal("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
    }

    // Whatever a stored record holds, reading it never fails the batch: a batch that throws is read again forever and holds
    // back the change feed of its whole lease. The serializer reads a null into a required string, so a null time would
    // throw ArgumentNullException later, an invalid time FormatException.
    [Theory]
    [InlineData("\"Time\": null, \"Changes\": []")]
    [InlineData("\"Time\": \"yesterday\", \"Changes\": []")]
    [InlineData("\"Time\": 12, \"Changes\": []")]
    [InlineData("\"Time\": \"2026-12-06T10:00:00.0000000+00:00\", \"Changes\": [ { \"Kind\": \"Annotation\" } ]")]
    [InlineData("\"Time\": \"2026-12-06T10:00:00.0000000+00:00\", \"Changes\": [], \"Actor\": \"someone\"")]
    public void Read_ARecordWithABrokenProperty_IsReportedAndLeftOut(string properties)
    {
        var fine = Record(ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated));
        var broken = $$"""{ "id": "chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "RecordKind": "change", "Organization": "northwind", "PartitionKey": "crm.rst.billing", "Project": "crm", "View": "default", "ttl": 60, {{properties}} }""";
        var unreadable = new List<string?>();

        var records = ChangeRecordDocuments.Read(Documents(broken, Stored(fine)), (id, _) => unreadable.Add(id));

        records.Should().ContainSingle().Which.Id.Should().Be(fine.Id);
        unreadable.Should().Equal("chg.0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{ "id": 1, "RecordKind": "change" }""")]
    [InlineData("""{ "id": "chg.x", "RecordKind": 1 }""")]
    [InlineData("""{ "id": "chg.x" }""")]
    [InlineData("""{ "id": "evs.x", "RecordKind": "change" }""")]
    public void IsChangeRecord_AnythingElse_IsFalse(string json)
    {
        using var document = JsonDocument.Parse(json);

        ChangeRecordDocuments.IsChangeRecord(document.RootElement).Should().BeFalse();
        ChangeRecordDocuments.TryRead(document.RootElement, out var record).Should().BeFalse();
        record.Should().BeNull();
    }

    private static ChangeRecord Record(params ChangeEntry[] entries)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(Time),
            Organization = "northwind",
            PartitionKey = "crm.rst.billing",
            Project = "crm",
            View = "default",
            Time = Time,
            Changes = entries,
        };
    }

    // The record as the Cosmos SDK writes it (Newtonsoft, nulls left out) with the system properties of a stored item.
    private static string Stored(ChangeRecord record)
    {
        var json = JObject.FromObject(
            ChangeRecordEntity.FromRecord(record, record.PartitionKey!, 604_800),
            Newtonsoft.Json.JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
        json["_rid"] = "abc==";
        json["_etag"] = "\"0000\"";
        json["_ts"] = 1_796_000_000;
        json["_lsn"] = 42;
        return json.ToString(Formatting.None);
    }

    private static IReadOnlyList<JsonElement> Documents(params string[] items)
    {
        return items.Select(item => JsonDocument.Parse(item).RootElement.Clone()).ToList();
    }
}
