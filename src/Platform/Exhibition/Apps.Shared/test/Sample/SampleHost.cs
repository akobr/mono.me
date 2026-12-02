using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// The sample application as a service, over a Solution of the data set.
internal static class SampleHost
{
    public const string Crm = "crm";
    public const string Cad = "cad";

    public const string RocketSkates = "exe.acme.crm.rocket-skates";
    public const string TunnelPainting = "exe.acme.crm.tunnel-painting";
    public const string TalentAcquisition = "exe.globex.crm.talent-acquisition";
    public const string AnvilLogistics = "exe.acme.cad.anvil-logistics";

    public static Task<ExhibitionAppHost> StartAsync(string solution = Crm, Action<ExhibitionAppHostOptions>? configure = null, bool readsJob = false, object? choices = null)
    {
        return ExhibitionAppHost.StartAsync(
            solution,
            builder => builder.AddExhibitionApp(new SampleApp(solution, readsJob, choices)),
            app => app.UseExhibitionApp(),
            configure);
    }
}
