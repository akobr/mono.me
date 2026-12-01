using System.Text.Json;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The settings that every application has: application, branding, support and features, from the same places of a
// resolved document.
public class CommonSettingsTests
{
    private const string DefaultColor = "#2F6FDE";

    [Fact]
    public void TheyComeFromTheirPlacesOfTheDocument()
    {
        var settings = Read("""
            {
              "application": { "name": "BoomDesk", "version": "3.14.0", "url": "https://boomdesk.acme.example/v2", "apiKeyReference": "kv://acme-vault/boomdesk-api-key" },
              "branding": { "primaryColor": "#E8412C", "logo": "https://portal.acme.example/logo.svg", "tagline": "Quality products. Questionable outcomes." },
              "solution": { "supportTier": "platinum", "sla": { "responseMinutes": 60, "uptimePercent": 99.9 }, "support": { "email": "help@fourthwall.example" } },
              "features": ["accounts", "sso"]
            }
            """);

        settings.Application.ShouldBe(new ApplicationSettings("BoomDesk", "3.14.0", "https://boomdesk.acme.example/v2", null, null));
        settings.Branding.ShouldBe(new BrandingSettings("#E8412C", "Quality products. Questionable outcomes."));
        settings.Support.ShouldBe(new SupportSettings("platinum", 60));
        settings.Features.ShouldBe(["accounts", "sso"]);
    }

    [Fact]
    public void AnApplication_HasAnUrl_AWorkspaceOrALicenseServer()
    {
        Read("""{ "application": { "name": "ScorpioSlack", "workspace": "globex" } }""").Application
            .ShouldBe(new ApplicationSettings("ScorpioSlack", null, null, "globex", null));
        Read("""{ "application": { "name": "LooneyCAD", "licenseServer": "licenses.acme.example:27000" } }""").Application
            .ShouldBe(new ApplicationSettings("LooneyCAD", null, null, null, "licenses.acme.example:27000"));
    }

    [Fact]
    public void WithoutThem_OnlyTheColorAndTheFeaturesAreThere()
    {
        var settings = Read("{}");

        settings.Application.ShouldBe(new ApplicationSettings(null, null, null, null, null));
        settings.Branding.ShouldBe(new BrandingSettings(DefaultColor, null));
        settings.Support.ShouldBe(new SupportSettings(null, null));
        settings.Features.ShouldBeEmpty();

        SettingsJson.ToObject(settings)!.ToJsonString().ShouldBe($$"""{"application":{},"branding":{"primaryColor":"{{DefaultColor}}"},"support":{},"features":[]}""");
    }

    // The SPA sets the color as a fill, so nothing but #RRGGBB may ever get there.
    [Theory]
    [InlineData("#E8412C", "#E8412C")]
    [InlineData("#0e8a7d", "#0e8a7d")]
    [InlineData("#7A2BD1", "#7A2BD1")]
    [InlineData("red", DefaultColor)]
    [InlineData("#FFF", DefaultColor)]
    [InlineData("#E8412C;background:url(https://evil.example)", DefaultColor)]
    [InlineData(" #E8412C", DefaultColor)]
    [InlineData("#E8412C\n", DefaultColor)]
    [InlineData("E8412C", DefaultColor)]
    [InlineData("#E8412CFF", DefaultColor)]
    [InlineData("rgb(232, 65, 44)", DefaultColor)]
    [InlineData("@annotation(sbt.acme, brandColor)", DefaultColor)]
    [InlineData("", DefaultColor)]
    public void TheBrandColor_IsSixHexDigits_OrTheApplicationsOwn(string color, string expected)
    {
        var document = new JObject { ["branding"] = new JObject { ["primaryColor"] = color } };

        CommonSettings.Read(new ConfigurationReader(document), DefaultColor).Branding.PrimaryColor.ShouldBe(expected);
    }

    [Theory]
    [InlineData("""{ "branding": { "primaryColor": 15221036 } }""")]
    [InlineData("""{ "branding": { "primaryColor": null } }""")]
    [InlineData("""{ "branding": { "primaryColor": ["#E8412C"] } }""")]
    [InlineData("""{ "branding": "#E8412C" }""")]
    public void AColorThatIsNoString_IsTheApplicationsOwn(string document)
    {
        Read(document).Branding.PrimaryColor.ShouldBe(DefaultColor);
    }

    // A math binding answers a decimal, and a document may hold anything.
    [Theory]
    [InlineData("""{ "solution": { "sla": { "responseMinutes": 5.0 } } }""", 5)]
    [InlineData("""{ "solution": { "sla": { "responseMinutes": "5" } } }""", null)]
    [InlineData("""{ "solution": { "sla": { "responseMinutes": 7.5 } } }""", null)]
    [InlineData("""{ "solution": { "sla": 5 } }""", null)]
    public void TheMinutesToRespond_AreAWholeNumberOrAbsent(string document, int? expected)
    {
        Read(document).Support.ResponseMinutes.ShouldBe(expected);
    }

    // The application's settings follow the common ones in one object, and what is null is left out at every depth.
    [Fact]
    public void TheSettingsOfATenant_AreOneObject_WithoutNulls()
    {
        var common = Read("""{ "application": { "name": "BoomDesk" }, "features": ["sso"] }""");
        var own = new Own(new Inner("BOOM", null), null, 100_000_000_000L, 0, [1, 2]);

        var merged = SettingsJson.Merge(common, own);

        merged.ToJsonString().ShouldBe(
            $$"""{"application":{"name":"BoomDesk"},"branding":{"primaryColor":"{{DefaultColor}}"},"support":{},"features":["sso"],"tickets":{"prefix":"BOOM"},"amount":100000000000,"gravity":0,"numbers":[1,2]}""");
    }

    [Fact]
    public void ASettingOfTheApplication_NamedLikeACommonOne_IsAMistake()
    {
        Should.Throw<ArgumentException>(() => SettingsJson.Merge(Read("{}"), new Clash("mine")));
    }

    // The scenarios name paths of the settings, and "status" is theirs for the status of the tenant.
    [Fact]
    public void ASettingOfTheApplication_NamedStatus_IsAMistake()
    {
        Should.Throw<ArgumentException>(() => SettingsJson.Merge(Read("{}"), new Reserved("Active")));
        Should.NotThrow(() => SettingsJson.Merge(Read("{}"), new Own(new Inner("status", null), null, 0, 0, [])));
    }

    private static CommonSettings Read(string document)
    {
        return CommonSettings.Read(new ConfigurationReader(JObject.Parse(document)), DefaultColor);
    }

    private sealed record Own(Inner Tickets, Inner? Customers, long Amount, double Gravity, IReadOnlyList<int> Numbers);

    private sealed record Inner(string? Prefix, string? Missing);

    private sealed record Clash(string Branding);

    private sealed record Reserved(string Status);
}
