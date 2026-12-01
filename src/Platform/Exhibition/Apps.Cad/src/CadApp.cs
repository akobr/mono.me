using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Cad;

// The CAD of Fourth Wall Software: LooneyCAD for Acme Corp, one tenant per AppUsage of rst.cad. A tenant drops the
// parts of its catalog off a ledge, and its configuration decides what happens to them. Besides the tenant's own
// document the application reads the JobInstance of the tenant's GravitySuspensionWorker, and shows it as the
// setting "job": the worker is what holds a part in mid-air.
public sealed class CadApp : ExhibitionApp<CadSettings, CadState>
{
    public const string SimulationsAction = "simulations";

    // How many simulations of a session a tenant keeps.
    public const int KeptSimulations = 5;

    // The Job of CAD whose JobInstance a tenant has: uxe.{company}.cad.{department}.gravity-suspension-worker.
    public const string WorkerJob = "gravity-suspension-worker";

    private static readonly CadState NoSimulations = new([]);

    public override string Name => "cad";

    // The graphite of a drafting pencil, for a Company without a brand color.
    public override string DefaultBrandColor => "#4A5A6A";

    // The annotation key of the JobInstance that the application reads for a tenant.
    public static string JobKeyOf(Tenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        return $"uxe.{tenant.Company}.{tenant.Application}.{tenant.Department}.{WorkerJob}";
    }

    // No simulation yet, in any tenant.
    public override CadState EmptyState(Tenant tenant)
    {
        return NoSimulations;
    }

    // The tenant without its JobInstance: LooneyCAD with no worker at the ledge.
    public override CadSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
    {
        return Read(configuration, ConfigurationReader.Empty);
    }

    // The reader of the JobInstance is empty while that document could not be read: then the tenant has no job.
    public override CadSettings ReadSettings(Tenant tenant, ConfigurationReader configuration, IReadOnlyDictionary<string, ConfigurationReader> extras)
    {
        return Read(configuration, extras.GetValueOrDefault(JobKeyOf(tenant), ConfigurationReader.Empty));
    }

    public override IReadOnlyList<string> ExtraKeys(Tenant tenant)
    {
        return [JobKeyOf(tenant)];
    }

    public override void MapActions(ActionMap<CadSettings, CadState> actions)
    {
        actions.Map<SimulationRequest>(SimulationsAction, Simulate);
    }

    private static CadSettings Read(ConfigurationReader configuration, ConfigurationReader job)
    {
        return new CadSettings(
            configuration.String("cad.units"),
            configuration.Number("cad.precisionMm"),
            configuration.Has("cad.simulation")
                ? new SimulationSettings(
                    configuration.Number("cad.simulation.gravity"),
                    configuration.Bool("cad.simulation.friction"),
                    configuration.String("cad.simulation.structuralIntegrity"),
                    configuration.Bool("cad.simulation.looseObjectScan"),
                    configuration.Int("cad.simulation.ledgeDetectionCm"))
                : null,
            configuration.Has("cad.rendering")
                ? new RenderingSettings(
                    configuration.String("cad.rendering.engine"),
                    configuration.Int("cad.rendering.maxSamples"),
                    configuration.Bool("cad.rendering.outlines"),
                    configuration.String("cad.rendering.style"),
                    configuration.Bool("cad.rendering.speedLines"))
                : null,
            configuration.Strings("cad.export.formats"),
            configuration.Strings("cad.catalogParts", []),
            configuration.Strings("cad.projects"),
            configuration.Has("cad.collaboration") ? new CollaborationSettings(configuration.Int("cad.collaboration.maxEditors")) : null,
            configuration.Has("physics")
                ? new PhysicsSettings(configuration.String("physics.gravity"), configuration.Int("physics.gravityDelayMs"))
                : null,
            configuration.Has("inventory")
                ? new InventorySettings(configuration.Number("inventory.anvilStockTons"), configuration.Number("inventory.reorderAtTons"))
                : null,
            configuration.Has("toonSafety")
                ? new SafetySettings(configuration.String("toonSafety.hazardLevel"), configuration.Strings("toonSafety.mandatoryGear"))
                : null,
            ReadJob(job));
    }

    // The document of a JobInstance also holds everything that it inherits, the physics of its Department included.
    // Only its job is the worker's.
    private static JobSettings? ReadJob(ConfigurationReader job)
    {
        if (!job.Has("job"))
        {
            return null;
        }

        return new JobSettings(
            job.Has("job.scan")
                ? new JobScanSettings(job.Strings("job.scan.objects"), job.Int("job.scan.minWeightKg"), job.Int("job.scan.intervalSeconds"))
                : null,
            job.Has("job.suspend")
                ? new JobSuspendSettings(job.String("job.suspend.until"), job.Int("job.suspend.hangTimeMs"))
                : null,
            job.String("job.onTimeout"));
    }

    // A simulation drops one part of the tenant's catalog, and the tenant's settings of the moment decide the rest.
    private static ActionOutcome<CadState> Simulate(ActionContext<CadSettings, CadState> context, SimulationRequest request)
    {
        // The part of the list, not the text that came: nothing a visitor sends is kept or answered.
        var part = context.Settings.CatalogParts.FirstOrDefault(item => string.Equals(item, request.Part, StringComparison.Ordinal));

        if (part is null)
        {
            return context.Invalid("A simulation takes a part: one of catalogParts of this tenant's settings.");
        }

        var result = LedgeSimulation.Drop(part, context.Settings);

        return context.Done(result, new CadState([.. context.State.Simulations.TakeLast(KeptSimulations - 1), result]));
    }
}
