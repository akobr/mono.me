using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The JSON that the SPA is built against, and that the fixture files of its mock are written with.
public sealed class ExhibitionJsonTests
{
    [Fact]
    public void Members_AreCamelCase_EnumsAreWords_NullsAreWritten()
    {
        var json = JsonSerializer.Serialize(Sample.Create(), ExhibitionJson.Options);

        json.ShouldBe(
            """{"tenantKey":"exe.acme.crm.rocket-skates","status":"ScheduledLater","error":null,"readAt":"2026-12-01T10:00:03Z","settings":{"tickets.prefix":"BOOM","Seats":3}}""");
    }

    [Fact]
    public async Task MinimalApis_WriteTheSameJson()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/api/things"));

        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ShouldBe(JsonSerializer.Serialize(Sample.Create(), ExhibitionJson.Options));
    }

    [Fact]
    public async Task MinimalApis_ReadTheSameJson()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.PostBody("/api/things", """{ "EMPLOYEE": "Wile", "days": 2 }""", "application/json"));

        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"employee":"Wile","days":2}""");
    }

    // The keys of a dictionary are data: a path of settings, an annotation key. A naming policy would rewrite them.
    [Fact]
    public void DictionaryKeys_StayAsTheyAre()
    {
        var settings = new Dictionary<string, object?> { ["Tickets.Prefix"] = "KABOOM", ["exe.acme.crm.rocket-skates"] = null };

        JsonSerializer.Serialize(settings, ExhibitionJson.Options)
            .ShouldBe("""{"Tickets.Prefix":"KABOOM","exe.acme.crm.rocket-skates":null}""");
    }

    // A setting that does not apply to a tenant is absent, not null: the applications build settings as objects that
    // have only what was added.
    [Fact]
    public void JsonObject_HasOnlyWhatWasAdded()
    {
        var settings = new JsonObject { ["seats"] = 3 };

        JsonSerializer.Serialize(new { settings }, ExhibitionJson.Options).ShouldBe("""{"settings":{"seats":3}}""");
    }

    [Theory]
    [InlineData("2026-12-01T10:00:03Z", "2026-12-01T10:00:03Z")]
    [InlineData("2026-12-01T11:00:03+01:00", "2026-12-01T10:00:03Z")]
    [InlineData("2026-12-01T05:00:03.25-05:00", "2026-12-01T10:00:03.250Z")]
    [InlineData("2026-12-01T10:00:03.1234567Z", "2026-12-01T10:00:03.123Z")]
    [InlineData("2026-12-01T10:00:03.0004Z", "2026-12-01T10:00:03Z")]
    public void Times_AreUtcWithZ(string time, string expected)
    {
        var value = DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

        JsonSerializer.Serialize(value, ExhibitionJson.Options).ShouldBe($"\"{expected}\"");
        JsonSerializer.Serialize<DateTimeOffset?>(value, ExhibitionJson.Options).ShouldBe($"\"{expected}\"");
    }

    [Fact]
    public void Times_AreReadBack()
    {
        var value = new DateTimeOffset(2026, 12, 1, 10, 0, 3, 250, TimeSpan.Zero);

        var read = JsonSerializer.Deserialize<DateTimeOffset>(JsonSerializer.Serialize(value, ExhibitionJson.Options), ExhibitionJson.Options);

        read.ShouldBe(value);
    }

    [Fact]
    public void Enums_AreReadFromTheirNamesOnly()
    {
        JsonSerializer.Deserialize<SampleStatus>("\"Disabled\"", ExhibitionJson.Options).ShouldBe(SampleStatus.Disabled);
        JsonSerializer.Deserialize<SampleStatus>("\"disabled\"", ExhibitionJson.Options).ShouldBe(SampleStatus.Disabled);

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<SampleStatus>("1", ExhibitionJson.Options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<SampleStatus>("\"Retired\"", ExhibitionJson.Options));
    }

    [Fact]
    public void Numbers_AreReadFromNumbersOnly()
    {
        JsonSerializer.Deserialize<SampleRequest>("""{ "employee": "Wile", "days": 2 }""", ExhibitionJson.Options)
            .ShouldBe(new SampleRequest("Wile", 2));

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<SampleRequest>("""{ "employee": "Wile", "days": "2" }""", ExhibitionJson.Options));
    }

    // A body is read as UTF-8 only. Another charset is no content type of the services, whether the runtime knows it
    // (utf-16), does not (windows-1252 without its code page, a made-up name) or would stumble over its quotes.
    [Theory]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/json; charset=UTF-8", true)]
    [InlineData("application/json;charset=utf-8; boundary=anvil", true)]
    [InlineData("application/problem+json", true)]
    [InlineData("application/json; charset=utf-16", false)]
    [InlineData("application/json; charset=windows-1252", false)]
    [InlineData("application/json; charset=the-anvil", false)]
    [InlineData("application/json; charset=\"utf-8\"", false)]
    [InlineData("text/plain", false)]
    [InlineData("text/plain; charset=utf-8", false)]
    [InlineData("not a content type", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ContentType_IsJsonInUtf8(string? contentType, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = contentType;

        ExhibitionJson.IsContentTypeOf(context.Request).ShouldBe(expected);
    }

    // Quotes and letters beyond ASCII stay readable: the answers are JSON for a client, never text inside a page.
    [Fact]
    public void Texts_StayReadable()
    {
        JsonSerializer.Serialize("We're sorry: <BOOM> & co. … č", ExhibitionJson.Options)
            .ShouldBe("\"We're sorry: <BOOM> & co. … č\"");
    }

    [Fact]
    public void Indented_IsTheSameJsonForAFile()
    {
        var json = JsonSerializer.Serialize(new SampleRequest("Wile", 2), ExhibitionJson.Indented);

        json.ShouldBe("{\n  \"employee\": \"Wile\",\n  \"days\": 2\n}");
        JsonNode.DeepEquals(JsonNode.Parse(json), JsonSerializer.SerializeToNode(new SampleRequest("Wile", 2), ExhibitionJson.Options)).ShouldBeTrue();
    }

    // Shared by every service and every test of the process: nobody changes them in passing.
    [Fact]
    public void Options_AreReadOnly()
    {
        ExhibitionJson.Options.IsReadOnly.ShouldBeTrue();
        ExhibitionJson.Indented.IsReadOnly.ShouldBeTrue();

        Should.Throw<InvalidOperationException>(() => ExhibitionJson.Options.WriteIndented = true);
    }

    [Fact]
    public void Apply_GivesOtherOptionsTheSameJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        ExhibitionJson.Apply(options);

        JsonSerializer.Serialize(Sample.Create(), options).ShouldBe(JsonSerializer.Serialize(Sample.Create(), ExhibitionJson.Options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<SampleRequest>("""{ "employee": "Wile", "days": "2" }""", options));
    }
}
