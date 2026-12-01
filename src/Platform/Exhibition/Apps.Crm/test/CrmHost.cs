using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// The CRM as it runs: its own Program in memory, over the stage of the data set at its baseline.
internal static class CrmHost
{
    public const string App = "crm";

    public const string RocketSkates = "exe.acme.crm.rocket-skates";
    public const string TunnelPainting = "exe.acme.crm.tunnel-painting";
    public const string TalentAcquisition = "exe.globex.crm.talent-acquisition";

    public static Task<ExhibitionAppHost> StartAsync(Action<ExhibitionAppHostOptions>? configure = null)
    {
        return ExhibitionAppHost.StartAsync<Program>(App, configure);
    }

    public static string Tickets(string tenant)
    {
        return $"/api/tenants/{tenant}/{CrmApp.TicketsAction}";
    }

    public static string TectonicDisruption(string tenant)
    {
        return $"/api/tenants/{tenant}/{CrmApp.TectonicDisruptionAction}";
    }
}
