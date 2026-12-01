using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// ScorpioSlack as it runs: its own Program in memory, over the stage of the data set at its baseline.
internal static class SocialHost
{
    public const string App = "social";

    // The channel #doomsday-device-ux, which runs a poll and gets 10 GIFs a day.
    public const string DoomsdayUx = "exe.globex.social.doomsday-ux";

    // The channel #welcome-to-cypress-creek, without a poll and with 50 GIFs a day.
    public const string TalentAcquisition = "exe.globex.social.talent-acquisition";

    // The documents that the two channels inherit from: the Solution and the Application.
    public const string Solution = "rst.social";
    public const string ScorpioSlack = "usg.globex.social";

    // The state of a visitor who did nothing yet.
    public const string EmptyState = """{"startedAt":null,"messages":[],"gifsToday":0,"votes":{"a":0,"b":0,"mine":null}}""";

    public static Task<ExhibitionAppHost> StartAsync(Action<ExhibitionAppHostOptions>? configure = null)
    {
        return ExhibitionAppHost.StartAsync<Program>(App, configure);
    }

    public static string Messages(string tenant)
    {
        return $"/api/tenants/{tenant}/{SocialApp.MessagesAction}";
    }

    public static string Gifs(string tenant)
    {
        return $"/api/tenants/{tenant}/{SocialApp.GifsAction}";
    }

    public static string PollVotes(string tenant)
    {
        return $"/api/tenants/{tenant}/{SocialApp.PollVotesAction}";
    }

    // One operation of a JSON Patch, as the Director writes a configuration.
    public static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }

    public static JArray Remove(string path)
    {
        return [new JObject { ["op"] = "remove", ["path"] = path }];
    }
}
