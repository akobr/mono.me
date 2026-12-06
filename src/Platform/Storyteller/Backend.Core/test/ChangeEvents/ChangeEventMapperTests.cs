using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The events of a change record: one per entry, with ids that stay the same for every duplicate, the lower-case
// CloudEvents attributes and PascalCase data in both serializers, and nothing of any content in either of them.
public class ChangeEventMapperTests
{
    private const string RecordGuid = "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b";
    private const string RecordId = ChangeRecordIds.Prefix + RecordGuid;
    private const string Source = "/organizations/northwind/projects/crm/views/default";

    // The property names that never belong to an event or a record, at any depth: content, values and secret material,
    // calculated documents and display names.
    private static readonly string[] DeniedNames =
    [
        "Content", "Value", "Values", "Encrypted", "WrappedKey", "Ciphertext", "Nonce", "Length", "Recipients", "CalculatedContent", "Name",
    ];

    private static readonly string[] AttributeNames = ["specversion", "id", "source", "type", "subject", "time", "datacontenttype", "sequence", "data"];

    // In a zone other than UTC, so the events show that they carry the time in UTC.
    private static readonly DateTimeOffset Time = new(2026, 12, 6, 11, 30, 15, 123, TimeSpan.FromHours(2));

    // An actor with every reference and a display name, which no event may carry.
    private static readonly AuditActor Actor = new()
    {
        Kind = AuditActorKind.Account,
        Id = "user_01",
        Name = "Jane Doe",
        Via = "mcp",
        ViaClient = "vscode",
    };

    // The JSON options of the API (Api.Functions/src/ApiServices.cs): names as they are, enums as strings, nulls left out.
    private static readonly JsonSerializerOptions ApiOptions = CreateApiOptions();

    private readonly ChangeEventMapper _mapper = new();

    // Every kind of record the writes produce: an annotation cascade with its configurations, a configuration write, an
    // invalidation of descendants (configuration and template origin) and the key/value writes.
    private static IReadOnlyDictionary<string, ChangeRecord> Records { get; } = new Dictionary<string, ChangeRecord>(StringComparer.Ordinal)
    {
        ["annotation-create"] = Record(
            null,
            ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Created, ChangeCause.Ancestor),
            ChangeEntry.ForAnnotation("unt.billing.nightly", ChangeOperations.Recreated, ChangeCause.Direct, "del-1"),
            ChangeEntry.ForConfiguration("unt.billing.nightly", ChangeOperations.Deleted, ChangeCause.Direct, deletionId: "del-1")),
        ["annotation-update"] = Record(null, ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Updated)),
        ["annotation-delete"] = Record(
            null,
            ChangeEntry.ForAnnotation("unt.billing.nightly", ChangeOperations.Deleted, ChangeCause.Cascade, "del-2"),
            ChangeEntry.ForConfiguration("unt.billing.nightly", ChangeOperations.Deleted, ChangeCause.Cascade, deletionId: "del-2"),
            ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Deleted, ChangeCause.Direct, "del-2")),
        ["annotation-restore"] = Record(
            null,
            ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Restored, ChangeCause.Direct, "del-2"),
            ChangeEntry.ForConfiguration("rst.billing", ChangeOperations.Restored, ChangeCause.Direct, deletionId: "del-2")),
        ["annotation-purge"] = Record(
            null,
            ChangeEntry.ForAnnotation("rst.billing", ChangeOperations.Purged, ChangeCause.Direct, "del-2"),
            ChangeEntry.ForConfiguration("rst.billing", ChangeOperations.Deleted, ChangeCause.Direct, deletionId: "del-2")),
        ["configuration-write"] = Record(null, ChangeEntry.ForConfiguration("rst.billing", ChangeOperations.Written, version: 3)),
        ["configuration-clear"] = Record(null, ChangeEntry.ForConfiguration("rst.billing", ChangeOperations.Cleared, version: 3)),
        ["invalidation-configuration"] = Record(
            ChangeOrigin.Configuration("rst.billing"),
            ChangeEntry.ForConfiguration("unt.billing.nightly", ChangeOperations.Invalidated, ChangeCause.Inherited),
            ChangeEntry.ForConfiguration("exe.shop.billing.prod", ChangeOperations.Invalidated, ChangeCause.Inherited)),
        ["invalidation-template"] = Record(
            ChangeOrigin.Template("unt"),
            ChangeEntry.ForConfiguration("unt.billing.nightly", ChangeOperations.Invalidated, ChangeCause.Inherited)),
        ["keyvalue-write"] = Record(
            null,
            ChangeEntry.ForKeyValue("db/Password", ChangeOperations.Created, 1, KeyValueProtection.Standard),
            ChangeEntry.ForKeyValue("feature/flag", ChangeOperations.Updated, 4, KeyValueProtection.Public)),
        ["keyvalue-protect"] = Record(null, ChangeEntry.ForKeyValue("db/Password", ChangeOperations.Reprotected, 2, KeyValueProtection.Hsm)),
        ["keyvalue-purge"] = Record(null, ChangeEntry.ForKeyValue("db/Password", ChangeOperations.Purged, 2, KeyValueProtection.Byok)),
    };

    public static TheoryData<ChangeKind, string, string> TypesOfOperations() => new()
    {
        { ChangeKind.Annotation, ChangeOperations.Created, "net.42for.storyteller.annotation.created" },
        { ChangeKind.Annotation, ChangeOperations.Recreated, "net.42for.storyteller.annotation.created" },
        { ChangeKind.Annotation, ChangeOperations.Updated, "net.42for.storyteller.annotation.updated" },
        { ChangeKind.Annotation, ChangeOperations.Deleted, "net.42for.storyteller.annotation.deleted" },
        { ChangeKind.Annotation, ChangeOperations.Restored, "net.42for.storyteller.annotation.restored" },
        { ChangeKind.Annotation, ChangeOperations.Purged, "net.42for.storyteller.annotation.purged" },
        { ChangeKind.Configuration, ChangeOperations.Written, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Patched, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Cleared, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Deleted, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Restored, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Imported, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.Configuration, ChangeOperations.Invalidated, "net.42for.storyteller.configuration.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Created, "net.42for.storyteller.keyvalue.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Updated, "net.42for.storyteller.keyvalue.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Reprotected, "net.42for.storyteller.keyvalue.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Deleted, "net.42for.storyteller.keyvalue.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Restored, "net.42for.storyteller.keyvalue.changed" },
        { ChangeKind.KeyValue, ChangeOperations.Purged, "net.42for.storyteller.keyvalue.changed" },
    };

    public static TheoryData<string> RecordKinds() => new(Records.Keys);

    [Theory]
    [MemberData(nameof(TypesOfOperations))]
    public void Map_GivesTheTypeOfTheKindAndTheOperation(ChangeKind kind, string operation, string type)
    {
        var record = Record(null, new ChangeEntry { Kind = kind, Key = "rst.billing", Operation = operation, Cause = ChangeCause.Direct });

        var change = _mapper.Map(record).ShouldHaveSingleItem();

        change.Type.ShouldBe(type);
        change.Data.Operation.ShouldBe(operation);
        ChangeEventTypes.GetFullType(kind, operation).ShouldBe(type);
        ChangeEventTypes.GetKind(type).ShouldBe(kind);
    }

    // The list of types is open: an operation this version does not know gets its own type of its kind.
    [Fact]
    public void Map_UnknownAnnotationOperation_GetsATypeOfItsOwn()
    {
        var change = _mapper.Map(Record(null, ChangeEntry.ForAnnotation("rst.billing", "Moved"))).ShouldHaveSingleItem();

        change.Type.ShouldBe("net.42for.storyteller.annotation.moved");
        change.Data.Operation.ShouldBe("Moved");
    }

    [Fact]
    public void Map_GivesOneEventPerEntry_InTheOrderOfTheEntries()
    {
        var record = Records["annotation-delete"];

        var changes = _mapper.Map(record);

        changes.Select(change => change.Id).ShouldBe([$"{RecordGuid}-0", $"{RecordGuid}-1", $"{RecordGuid}-2"]);
        changes.Select(change => change.Subject).ShouldBe(["unt.billing.nightly", "unt.billing.nightly", "rst.billing"]);
        changes.Select(change => change.Type).ShouldBe(
        [
            "net.42for.storyteller.annotation.deleted",
            "net.42for.storyteller.configuration.changed",
            "net.42for.storyteller.annotation.deleted",
        ]);

        foreach (var change in changes)
        {
            change.SpecVersion.ShouldBe("1.0");
            change.Source.ShouldBe(Source);
            change.DataContentType.ShouldBe("application/json");
            change.Sequence.ShouldBeNull("the log numbers the events");
            change.Time.ShouldBe(Time);
            change.Time.Offset.ShouldBe(TimeSpan.Zero);
        }
    }

    // A record processed twice gives the same events, so a consumer recognizes the duplicates by their ids.
    [Fact]
    public void Map_TheSameRecordTwice_GivesTheSameEvents()
    {
        var record = Records["invalidation-configuration"];

        var first = _mapper.Map(record);
        var second = _mapper.Map(record with { Changes = [.. record.Changes] });

        second.ShouldBe(first);
        JsonSerializer.Serialize(second, ApiOptions).ShouldBe(JsonSerializer.Serialize(first, ApiOptions));
    }

    [Fact]
    public void Map_CopiesTheEntryAndTheRecordIntoTheData()
    {
        var changes = _mapper.Map(Records["annotation-create"]);

        changes[0].Data.ShouldBe(new ChangeEventData
        {
            Operation = ChangeOperations.Created,
            Cause = ChangeCause.Ancestor,
            Actor = new ChangeEventActor { Kind = AuditActorKind.Account, Id = "user_01", Via = "mcp", ViaClient = "vscode" },
        });
        changes[1].Data.DeletionId.ShouldBe("del-1");
        changes[2].Data.ShouldBe(new ChangeEventData
        {
            Operation = ChangeOperations.Deleted,
            Cause = ChangeCause.Direct,
            DeletionId = "del-1",
            Actor = changes[0].Data.Actor,
        });

        var write = _mapper.Map(Records["configuration-write"]).ShouldHaveSingleItem();
        write.Data.Version.ShouldBe(3UL);
        write.Data.Protection.ShouldBeNull();

        var protect = _mapper.Map(Records["keyvalue-protect"]).ShouldHaveSingleItem();
        protect.Subject.ShouldBe("db/Password");
        protect.Data.Version.ShouldBe(2UL);
        protect.Data.Protection.ShouldBe(KeyValueProtection.Hsm);
        protect.Data.Cause.ShouldBe(ChangeCause.Direct);
    }

    [Fact]
    public void Map_GivesTheOriginToEveryInheritedEvent()
    {
        foreach (var change in _mapper.Map(Records["invalidation-configuration"]))
        {
            change.Data.Cause.ShouldBe(ChangeCause.Inherited);
            change.Data.Operation.ShouldBe(ChangeOperations.Invalidated);
            change.Data.Origin.ShouldBe(new ChangeEventOrigin { Kind = ChangeOriginKind.Configuration, Key = "rst.billing" });
        }

        _mapper.Map(Records["invalidation-template"]).ShouldHaveSingleItem()
            .Data.Origin.ShouldBe(new ChangeEventOrigin { Kind = ChangeOriginKind.Template, TypeCode = "unt" });
    }

    [Fact]
    public void Map_RecordWithoutActorOrOrigin_LeavesThemOut()
    {
        var record = Records["configuration-write"] with { Actor = null };

        var change = _mapper.Map(record).ShouldHaveSingleItem();
        var data = JObject.Parse(JsonSerializer.Serialize(change, ApiOptions))["data"].ShouldBeOfType<JObject>();

        change.Data.Actor.ShouldBeNull();
        change.Data.Origin.ShouldBeNull();
        data.Properties().Select(property => property.Name).ShouldBe(["Operation", "Cause", "Version"]);
    }

    [Fact]
    public void Map_RecordWithoutEntries_GivesNoEvents()
    {
        _mapper.Map(Record(null)).ShouldBeEmpty();
    }

    [Fact]
    public void GetSource_EscapesEverySegment()
    {
        ChangeEventMapper.GetSource("northwind", "crm", "default").ShouldBe(Source);
        ChangeEventMapper.GetSource("north wind", "crm/x", "a?b").ShouldBe("/organizations/north%20wind/projects/crm%2Fx/views/a%3Fb");
    }

    [Fact]
    public void GetRecordGuid_StripsThePrefixOfTheRecordId()
    {
        ChangeEventMapper.GetRecordGuid(RecordId).ShouldBe(RecordGuid);
        ChangeEventMapper.GetRecordGuid(RecordGuid).ShouldBe(RecordGuid);
    }

    // The ids sort as the records were created: a version 7 GUID of the record's time.
    [Fact]
    public void NewRecordId_IsAVersion7GuidOfTheTime()
    {
        var first = ChangeRecordIds.New(Time);
        var second = ChangeRecordIds.New(Time.AddMilliseconds(1));

        first.ShouldStartWith(ChangeRecordIds.Prefix);
        first.Length.ShouldBe(ChangeRecordIds.Prefix.Length + 32);
        Guid.ParseExact(first[ChangeRecordIds.Prefix.Length..], "N").Version.ShouldBe(7);
        string.CompareOrdinal(first, second).ShouldBeLessThan(0);
    }

    [Fact]
    public void ChangeActor_DropsTheDisplayName()
    {
        ChangeActor.From(Actor).ShouldBe(new ChangeActor { Kind = AuditActorKind.Account, Id = "user_01", Via = "mcp", ViaClient = "vscode" });
        ChangeActor.From(null).ShouldBeNull();
    }

    // Neither the events nor the record name any content, in the API's serializer or in Newtonsoft (the OpenAPI
    // document and the Cosmos serializer of the stored records and log), and the actor's display name is nowhere.
    [Theory]
    [MemberData(nameof(RecordKinds))]
    public void Events_CarryNoDeniedProperty_InEitherSerializer(string kind)
    {
        var record = Records[kind];
        var changes = _mapper.Map(record);

        foreach (var json in Serialize(changes).Append(Newtonsoft.Json.JsonConvert.SerializeObject(record)))
        {
            var names = PropertyNames(Parse(json)).ToList();

            names.ShouldNotContain(name => DeniedNames.Contains(name, StringComparer.OrdinalIgnoreCase), json);
            json.ShouldNotContain(Actor.Name!);
        }
    }

    [Fact]
    public void Events_HaveTheLowerCaseCloudEventsAttributes_InEitherSerializer()
    {
        var change = _mapper.Map(Records["invalidation-configuration"])[0] with { Sequence = "00000000000000000042" };

        foreach (var json in Serialize([change]))
        {
            var item = Parse(json).ShouldHaveSingleItem().ShouldBeOfType<JObject>();

            item.Properties().Select(property => property.Name).ShouldBe(AttributeNames, ignoreOrder: true);
            item["specversion"]!.Value<string>().ShouldBe("1.0");
            item["id"]!.Value<string>().ShouldBe($"{RecordGuid}-0");
            item["source"]!.Value<string>().ShouldBe(Source);
            item["type"]!.Value<string>().ShouldBe("net.42for.storyteller.configuration.changed");
            item["subject"]!.Value<string>().ShouldBe("unt.billing.nightly");
            DateTimeOffset.Parse(item["time"]!.Value<string>()!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(Time);
            item["datacontenttype"]!.Value<string>().ShouldBe("application/json");
            item["sequence"]!.Value<string>().ShouldBe("00000000000000000042");
        }
    }

    [Fact]
    public void Events_WithoutASequence_LeaveTheAttributeOut()
    {
        var change = _mapper.Map(Records["annotation-update"]).ShouldHaveSingleItem();

        foreach (var json in Serialize([change]))
        {
            var item = Parse(json).ShouldHaveSingleItem().ShouldBeOfType<JObject>();
            item.ContainsKey("sequence").ShouldBeFalse(json);
        }
    }

    // The data is PascalCase as the rest of the API, and its enums are strings in either serializer.
    [Fact]
    public void Events_HavePascalCaseDataWithEnumsAsStrings_InEitherSerializer()
    {
        var keyValue = _mapper.Map(Records["keyvalue-protect"]).ShouldHaveSingleItem();
        var inherited = _mapper.Map(Records["invalidation-template"]).ShouldHaveSingleItem();

        foreach (var json in Serialize([keyValue, inherited]))
        {
            var items = Parse(json);
            var keyValueData = items[0]!["data"].ShouldBeOfType<JObject>();
            var inheritedData = items[1]!["data"].ShouldBeOfType<JObject>();

            keyValueData.Properties().Select(property => property.Name).ShouldBe(["Operation", "Cause", "Version", "Protection", "Actor"]);
            keyValueData["Operation"]!.Value<string>().ShouldBe("Reprotected");
            keyValueData["Cause"]!.Value<string>().ShouldBe("Direct");
            keyValueData["Version"]!.Value<ulong>().ShouldBe(2UL);
            keyValueData["Protection"]!.Value<string>().ShouldBe("Hsm");
            keyValueData["Actor"].ShouldBeOfType<JObject>().Properties().Select(property => property.Name).ShouldBe(["Kind", "Id", "Via", "ViaClient"]);
            keyValueData["Actor"]!["Kind"]!.Value<string>().ShouldBe("Account");

            inheritedData["Cause"]!.Value<string>().ShouldBe("Inherited");
            inheritedData["Origin"].ShouldBeOfType<JObject>().Properties().Select(property => property.Name).ShouldBe(["Kind", "TypeCode"]);
            inheritedData["Origin"]!["Kind"]!.Value<string>().ShouldBe("Template");
        }
    }

    // The API (System.Text.Json) and the stored log (Newtonsoft through the Cosmos serializer) write the same event, and
    // each reads what the other wrote.
    [Theory]
    [MemberData(nameof(RecordKinds))]
    public void Events_AreTheSameInBothSerializers(string kind)
    {
        var changes = _mapper.Map(Records[kind]).Select(change => change with { Sequence = "00000000000000000007" }).ToList();

        var apiJson = JsonSerializer.Serialize(changes, ApiOptions);
        var newtonsoftJson = Newtonsoft.Json.JsonConvert.SerializeObject(changes);

        JToken.DeepEquals(Parse(apiJson), Parse(newtonsoftJson)).ShouldBeTrue($"{apiJson}\n{newtonsoftJson}");
        Newtonsoft.Json.JsonConvert.DeserializeObject<List<ChangeCloudEvent>>(apiJson).ShouldBe(changes);
        JsonSerializer.Deserialize<List<ChangeCloudEvent>>(newtonsoftJson, ApiOptions).ShouldBe(changes);
    }

    private static ChangeRecord Record(ChangeOrigin? origin, params ChangeEntry[] entries)
    {
        return new ChangeRecord
        {
            Id = RecordId,
            Organization = "northwind",
            PartitionKey = "crm.rst.billing",
            Project = "crm",
            View = "default",
            Time = Time,
            Actor = ChangeActor.From(Actor),
            Origin = origin,
            Changes = entries,
        };
    }

    // The events as the API writes them, as System.Text.Json writes them without options, and as Newtonsoft writes them.
    private static IEnumerable<string> Serialize(IReadOnlyList<ChangeCloudEvent> changes)
    {
        yield return JsonSerializer.Serialize(changes, ApiOptions);
        yield return JsonSerializer.Serialize(changes);
        yield return Newtonsoft.Json.JsonConvert.SerializeObject(changes);
    }

    // Dates stay strings, so both serializers' output compares as written.
    private static JToken Parse(string json)
    {
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(json)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        return JToken.ReadFrom(reader);
    }

    private static IEnumerable<string> PropertyNames(JToken token)
    {
        var tokens = token is JContainer container ? container.DescendantsAndSelf() : [token];
        return tokens.OfType<JProperty>().Select(property => property.Name);
    }

    private static JsonSerializerOptions CreateApiOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = new NoChangeNamingPolicy(),
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
        };

        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new JObjectConverter());
        return options;
    }
}
