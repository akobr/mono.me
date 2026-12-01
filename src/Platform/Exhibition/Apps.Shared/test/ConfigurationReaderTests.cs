using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The reader of a resolved document: typed reads by path, with nothing (or the fallback) for whatever is not there
// as asked. It never throws.
public class ConfigurationReaderTests
{
    private const string Document = """
        {
          "crm": {
            "tickets": { "prefix": "BOOM", "numberFormat": "BOOM-000000" },
            "ransom": { "defaultAmount": 100000000000, "escrowPin": "@secret(globex.lairforce.escrowPin)" },
            "ticketCategories": ["failed-to-stop", "ignition-stuck"],
            "mixed": ["a", 1],
            "bound": ["a", "@public(globex.takeover.target)"],
            "empty": []
          },
          "hr": {
            "leave": { "totalDays": 27.0, "halfDays": 27.5 },
            "onboarding": { "durationDays": 0.5 },
            "dressCode": { "default": "casual", "neckties": false }
          },
          "cad": { "simulation": { "gravity": 0 } },
          "appUsage": { "seats": 128.0, "enabled": true, "nothing": null, "text": "17", "huge": 1e30, "negative": -3, "empty": "" }
        }
        """;

    private static readonly ConfigurationReader Reader = new(JObject.Parse(Document));

    [Fact]
    public void String_ReadsAString_AndNothingElse()
    {
        Reader.String("crm.tickets.prefix").ShouldBe("BOOM");
        Reader.String("appUsage.empty").ShouldBe(string.Empty);
        Reader.String("appUsage.seats").ShouldBeNull();
        Reader.String("appUsage.enabled").ShouldBeNull();
        Reader.String("crm.tickets").ShouldBeNull();
        Reader.String("crm.ticketCategories").ShouldBeNull();
        Reader.String("appUsage.seats", "none").ShouldBe("none");
    }

    // A machine without the right to read secrets gets the binding of a secret as it is stored.
    [Fact]
    public void ABindingThatStayedAsText_IsNothing()
    {
        Reader.String("crm.ransom.escrowPin").ShouldBeNull();
        Reader.String("crm.ransom.escrowPin", "kept safe").ShouldBe("kept safe");
        Reader.Has("crm.ransom.escrowPin").ShouldBeFalse();
        Reader.Strings("crm.bound").ShouldBeNull();
    }

    // A math binding answers a decimal, so a whole number arrives as 27.0.
    [Fact]
    public void Int_TakesAWholeNumber_AlsoWrittenAsAFloat()
    {
        Reader.Int("hr.leave.totalDays").ShouldBe(27);
        Reader.Int("appUsage.seats").ShouldBe(128);
        Reader.Int("appUsage.negative").ShouldBe(-3);
        Reader.Int("cad.simulation.gravity").ShouldBe(0);
        Reader.Int("hr.leave.halfDays").ShouldBeNull();
        Reader.Int("appUsage.text").ShouldBeNull();
        Reader.Int("appUsage.enabled").ShouldBeNull();
        Reader.Int("hr.leave.halfDays", 5).ShouldBe(5);
    }

    [Fact]
    public void ANumberBeyond32Bits_IsALong_AndNoInt()
    {
        Reader.Long("crm.ransom.defaultAmount").ShouldBe(100_000_000_000L);
        Reader.Int("crm.ransom.defaultAmount").ShouldBeNull();
        Reader.Int("crm.ransom.defaultAmount", 7).ShouldBe(7);
        Reader.Long("hr.leave.totalDays").ShouldBe(27L);
        Reader.Long("appUsage.huge").ShouldBeNull();
        Reader.Long("appUsage.huge", 1).ShouldBe(1L);
    }

    [Fact]
    public void Number_TakesAnyNumber()
    {
        Reader.Number("hr.onboarding.durationDays").ShouldBe(0.5);
        Reader.Number("cad.simulation.gravity").ShouldBe(0);
        Reader.Number("appUsage.seats").ShouldBe(128);
        Reader.Number("appUsage.huge").ShouldBe(1e30);
        Reader.Number("appUsage.text").ShouldBeNull();
        Reader.Number("appUsage.text", 9.81).ShouldBe(9.81);
    }

    [Fact]
    public void Bool_TakesTrueAndFalse_AndNothingElse()
    {
        Reader.Bool("appUsage.enabled").ShouldBe(true);
        Reader.Bool("hr.dressCode.neckties").ShouldBe(false);
        Reader.Bool("appUsage.text").ShouldBeNull();
        Reader.Bool("cad.simulation.gravity").ShouldBeNull();
        Reader.Bool("appUsage.text", true).ShouldBeTrue();
    }

    [Fact]
    public void Strings_TakesAnArrayOfStrings_AsAWhole()
    {
        Reader.Strings("crm.ticketCategories").ShouldBe(["failed-to-stop", "ignition-stuck"]);
        Reader.Strings("crm.empty").ShouldBe([]);
        Reader.Strings("crm.mixed").ShouldBeNull();
        Reader.Strings("crm.tickets.prefix").ShouldBeNull();
        Reader.Strings("crm.mixed", ["fallback"]).ShouldBe(["fallback"]);
    }

    [Fact]
    public void Json_GivesAnObjectOrAnArrayAsItIs()
    {
        Reader.Json("hr.dressCode")!.Value.GetRawText().ShouldBe("""{"default":"casual","neckties":false}""");
        Reader.Json("crm.ticketCategories")!.Value.GetArrayLength().ShouldBe(2);
        Reader.Json("crm.tickets.prefix").ShouldBeNull();
        Reader.Json("appUsage.nothing").ShouldBeNull();
    }

    [Fact]
    public void Has_TellsAValueFromNothing()
    {
        Reader.Has("crm.tickets").ShouldBeTrue();
        Reader.Has("crm.ticketCategories").ShouldBeTrue();
        Reader.Has("appUsage.empty").ShouldBeTrue();
        Reader.Has("appUsage.nothing").ShouldBeFalse();
        Reader.Has("crm.customers").ShouldBeFalse();
    }

    [Theory]
    [InlineData("crm.missing")]
    [InlineData("missing.tickets.prefix")]
    [InlineData("crm.tickets.prefix.deeper")]
    [InlineData("crm.ticketCategories.0")]
    [InlineData("appUsage.nothing")]
    [InlineData("appUsage.nothing.deeper")]
    [InlineData("CRM.tickets.prefix")]
    [InlineData("crm..prefix")]
    [InlineData(".")]
    [InlineData("")]
    public void AMemberThatIsNotThere_IsNothingForEveryRead(string path)
    {
        Reader.Has(path).ShouldBeFalse();
        Reader.String(path).ShouldBeNull();
        Reader.Int(path).ShouldBeNull();
        Reader.Long(path).ShouldBeNull();
        Reader.Number(path).ShouldBeNull();
        Reader.Bool(path).ShouldBeNull();
        Reader.Strings(path).ShouldBeNull();
        Reader.Json(path).ShouldBeNull();
    }

    [Fact]
    public void WithoutADocument_EveryReadIsItsFallback()
    {
        foreach (var reader in new[] { ConfigurationReader.Empty, new ConfigurationReader(null), new ConfigurationReader(new JObject()) })
        {
            reader.Has("crm").ShouldBeFalse();
            reader.String("crm.tickets.prefix", "TICKET").ShouldBe("TICKET");
            reader.Int("appUsage.seats", 1).ShouldBe(1);
            reader.Long("crm.ransom.defaultAmount", 2).ShouldBe(2);
            reader.Number("cad.simulation.gravity", 9.81).ShouldBe(9.81);
            reader.Bool("appUsage.enabled", true).ShouldBeTrue();
            reader.Strings("features", []).ShouldBeEmpty();
            reader.Json("hr.dressCode").ShouldBeNull();
        }
    }

    // Numbers that a document can hold and no .NET number can: more digits than 64 bits, and a float beyond a double.
    [Fact]
    public void ANumberThatFitsNothing_IsNothing_AndDoesNotThrow()
    {
        var reader = new ConfigurationReader(JObject.Parse("""{ "big": 123456789012345678901234567890, "bigger": 1e400, "small": -1e400 }"""));

        reader.Int("big").ShouldBeNull();
        reader.Long("big").ShouldBeNull();
        reader.Long("bigger").ShouldBeNull();
        reader.Number("bigger").ShouldBeNull();
        reader.Number("small").ShouldBeNull();
        reader.Int("bigger", 3).ShouldBe(3);
    }
}
