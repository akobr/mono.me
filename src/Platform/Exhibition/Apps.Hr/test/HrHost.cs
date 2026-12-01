using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// HR as it runs: its own Program in memory, over the stage of the data set at its baseline.
internal static class HrHost
{
    public const string App = "hr";

    public const string AnvilLogistics = "exe.acme.hr.anvil-logistics";
    public const string RocketSkates = "exe.acme.hr.rocket-skates";
    public const string TunnelPainting = "exe.acme.hr.tunnel-painting";
    public const string TalentAcquisition = "exe.globex.hr.talent-acquisition";

    // ToonDayHR, the Application of the three tenants of Acme Corp, and HR, the Solution of all four.
    public const string ToonDayHr = "usg.acme.hr";
    public const string Solution = "rst.hr";

    // The state of a visitor who did nothing yet, per tenant, as the application answers it.
    public const string AnvilLogisticsRoster =
        """{"startedAt":null,"employees":[{"id":"ann-vill","name":"Ann Vill","role":"Senior Anvil Rigger","livesLost":0,"leaveDaysTaken":0},{"id":"luke-downe","name":"Luke Downe","role":"Ledge Inspector","livesLost":0,"leaveDaysTaken":0},{"id":"miles-below","name":"Miles Below","role":"Canyon Floor Surveyor","livesLost":0,"leaveDaysTaken":0},{"id":"hugo-first","name":"Hugo First","role":"Drop Zone Volunteer","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":0}""";

    public const string RocketSkatesRoster =
        """{"startedAt":null,"employees":[{"id":"axel-rate","name":"Axel Rate","role":"Test Pilot","livesLost":0,"leaveDaysTaken":0},{"id":"otto-brakes","name":"Otto Brakes","role":"Brake Researcher","livesLost":0,"leaveDaysTaken":0},{"id":"crash-landon","name":"Crash Landon","role":"Landing Analyst","livesLost":0,"leaveDaysTaken":0},{"id":"cliff-hanger","name":"Cliff Hanger","role":"Test Track Marshal","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":0}""";

    public const string TunnelPaintingRoster =
        """{"startedAt":null,"employees":[{"id":"matt-finish","name":"Matt Finish","role":"Tunnel Painter","livesLost":0,"leaveDaysTaken":0},{"id":"perry-spective","name":"Perry Spective","role":"Vanishing Point Specialist","livesLost":0,"leaveDaysTaken":0},{"id":"dee-tour","name":"Dee Tour","role":"Road Sign Painter","livesLost":0,"leaveDaysTaken":0},{"id":"walter-wall","name":"Walter Wall","role":"Impact Tester","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":0}""";

    public const string TalentAcquisitionRoster =
        """{"startedAt":null,"employees":[{"id":"rhea-locate","name":"Rhea Locate","role":"Relocation Concierge","livesLost":0,"leaveDaysTaken":0},{"id":"dot-edline","name":"Dot Edline","role":"Aggressively Friendly Recruiter","livesLost":0,"leaveDaysTaken":0},{"id":"van-parker","name":"Van Parker","role":"Moving Truck Coordinator","livesLost":0,"leaveDaysTaken":0},{"id":"sy-esta","name":"Sy Esta","role":"Hammock Fitter","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":0}""";

    public static Task<ExhibitionAppHost> StartAsync(Action<ExhibitionAppHostOptions>? configure = null)
    {
        return ExhibitionAppHost.StartAsync<Program>(App, configure);
    }

    public static string Incidents(string tenant)
    {
        return $"/api/tenants/{tenant}/{HrApp.IncidentsAction}";
    }

    public static string LeaveRequests(string tenant)
    {
        return $"/api/tenants/{tenant}/{HrApp.LeaveRequestsAction}";
    }

    // One JSON Patch operation, as the Director sends it.
    public static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }

    // Changes a configuration on the stage and lets the idle interval pass, so the next request reads it.
    public static void Configure(ExhibitionAppHost host, string key, string path, JToken value)
    {
        host.Stage.PatchConfiguration(key, Replace(path, value)).ShouldBeTrue($"the patch of {path} on {key} must change the stage");
        host.Advance(ExhibitionAppHost.PastIdle);
    }
}
