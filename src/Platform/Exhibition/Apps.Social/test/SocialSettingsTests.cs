using _42.Platform.Exhibition.Apps.Shared;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// What ScorpioSlack reads from a document, without a host: a document that lacks a part, or holds something else in
// its place, gives a setting that is absent, and never an exception.
public class SocialSettingsTests
{
    private static readonly Tenant Channel = new()
    {
        Key = SocialHost.DoomsdayUx,
        Company = "globex",
        Application = "social",
        Department = "doomsday-ux",
    };

    private readonly SocialApp _app = new();

    [Fact]
    public void TheApplication_IsSocial_WithAColorOfItsOwn()
    {
        _app.Name.ShouldBe("social");
        _app.Solution.ShouldBe("social");
        CommonSettings.IsColor(_app.DefaultBrandColor).ShouldBeTrue();
        _app.ExtraKeys(Channel).ShouldBeEmpty();
    }

    [Fact]
    public void TheEmptyState_IsTheSameForEveryChannel_AndHoldsNothing()
    {
        var state = _app.EmptyState(Channel);

        state.ShouldBeSameAs(_app.EmptyState(Channel with { Key = SocialHost.TalentAcquisition, Department = "talent-acquisition" }));
        state.Messages.ShouldBeEmpty();
        state.GifsToday.ShouldBe(0);
        state.Votes.ShouldBe(new Votes(0, 0, null));
    }

    [Fact]
    public void WithoutADocument_EverySettingIsAbsent()
    {
        var settings = _app.ReadSettings(Channel, ConfigurationReader.Empty);

        settings.ShouldBe(new SocialSettings(null, null, null, null, null, null, null, null, null, null, null, null));
    }

    [Fact]
    public void AnEmptyDocument_IsNoDifferentFromNone()
    {
        _app.ReadSettings(Channel, Read("{}")).ShouldBe(_app.ReadSettings(Channel, ConfigurationReader.Empty));
    }

    // Members of another type, and bindings that the platform left as text, read as nothing. A part with nothing in
    // it is no part: the answer has no empty object.
    [Fact]
    public void ValuesOfAnotherType_AreAbsent_AndSoAreTheirParts()
    {
        var settings = _app.ReadSettings(Channel, Read(
            """
            {
              "appUsage": { "channel": 7, "members": "twelve", "teamBuilding": { "gifQuotaPerDay": "@annotation(\"/quota\", \"Context\")", "icebreaker": false } },
              "social": {
                "channels": { "defaults": ["#general", 5] },
                "messages": { "maxLength": "4000", "editWindowMinutes": 15.5 },
                "moderation": { "profanityFilter": "yes" },
                "gifs": { "enabled": 1, "rating": "@globex.slack.giphyRating", "favourites": "thumbs-up" },
                "countdown": { "title": ["East Coast"], "endsAt": 20261208, "message": null },
                "pinned": "Every doomsday device needs at least 4 cupholders.",
                "polls": { "enabled": "true", "question": 42 },
                "reactions": { "default": {} }
              },
              "lairCompliance": { "welcomeMessage": ["Hi there!"] }
            }
            """));

        settings.Channel.ShouldBeNull();
        settings.Members.ShouldBeNull();
        settings.Channels.ShouldBeNull();
        settings.Messages.ShouldBeNull();
        settings.Moderation.ShouldBeNull();
        settings.Gifs.ShouldBeNull();
        settings.Countdown.ShouldBeNull();
        settings.Pinned.ShouldBeNull();
        settings.Poll.ShouldBeNull();
        settings.Icebreaker.ShouldBeNull();
        settings.Reactions.ShouldBeNull();
        settings.WelcomeMessage.ShouldBeNull();
    }

    // One value is enough for a part, and the others of it are absent one by one.
    [Fact]
    public void APart_IsThere_WithOneOfItsValues()
    {
        var settings = _app.ReadSettings(Channel, Read(
            """
            {
              "social": {
                "messages": { "maxLength": 280, "editWindowMinutes": "soon" },
                "gifs": { "enabled": false },
                "countdown": { "message": "Any day now." },
                "polls": { "question": "Hammock or monorail?" }
              }
            }
            """));

        settings.Messages.ShouldBe(new MessageSettings(280, null));
        settings.Gifs.ShouldBe(new GifSettings(false, null, null, null));
        settings.Countdown.ShouldBe(new CountdownSettings(null, null, "Any day now."));
        settings.Poll.ShouldBe(new PollSettings(null, "Hammock or monorail?"));
    }

    // The quota is on the AppUsage and the rest of the GIFs on the Solution: either one alone makes the setting.
    [Fact]
    public void TheGifs_AreThere_WithTheQuotaAlone()
    {
        var settings = _app.ReadSettings(Channel, Read("""{ "appUsage": { "teamBuilding": { "gifQuotaPerDay": 10.0 } } }"""));

        settings.Gifs.ShouldBe(new GifSettings(null, null, null, 10));
    }

    [Theory]
    [InlineData("2026-12-08T10:00:00Z")]
    [InlineData("2026-12-08T10:00:00.000Z")]
    [InlineData("2026-12-08T10:00:00.1234567Z")]
    [InlineData("2026-12-08T04:00:00-06:00")]
    [InlineData("2026-12-08T11:00:00.5+01:00")]
    public void TheEndOfTheCountdown_IsKeptAsItIsWritten(string endsAt)
    {
        var settings = _app.ReadSettings(Channel, Read($$"""{ "social": { "countdown": { "endsAt": "{{endsAt}}" } } }"""));

        settings.Countdown.ShouldBe(new CountdownSettings(null, endsAt, null));
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("")]
    [InlineData("7 days")]
    [InlineData("2026-12-08")]
    [InlineData("2026-12-08T10:00:00")]
    [InlineData("December 8, 2026 10:00 AM")]
    [InlineData("@(globex.takeover.date, public)")]
    public void AnEndThatIsNoTime_IsNothing(string endsAt)
    {
        var settings = _app.ReadSettings(Channel, Read($$"""{ "social": { "countdown": { "title": "East Coast takeover", "endsAt": "{{endsAt}}" } } }"""));

        settings.Countdown.ShouldBe(new CountdownSettings("East Coast takeover", null, null));
    }

    // As the library reads a document: a date stays the text it is.
    private static ConfigurationReader Read(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return new ConfigurationReader(JObject.Load(reader));
    }
}
