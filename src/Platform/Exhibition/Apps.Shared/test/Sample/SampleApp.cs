namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// An application with the least of everything, over any Solution of the data set: two settings, a state that counts,
// one action with an input from a fixed list and one without an input. With a job it also reads the JobInstance of
// each tenant, as cad does.
internal sealed class SampleApp : ExhibitionApp<SampleSettings, SampleState>
{
    public const string AppName = "sample";
    public const string BrandColor = "#123456";

    // What an action takes. The safe is refused, and nothing else is a thing.
    public const string Anvil = "anvil";
    public const string Piano = "piano";
    public const string Safe = "safe";
    public const string SafeRefusal = "The safe stays where it is. Somebody is still under it.";

    private const string JobName = "gravity-suspension-worker";

    private static readonly SampleState Nothing = new([], 0);

    private readonly bool _readsJob;

    public SampleApp(string solution, bool readsJob = false, object? choices = null)
    {
        Solution = solution;
        Choices = choices;
        _readsJob = readsJob;
    }

    public override string Name => AppName;

    public override string Solution { get; }

    public override string DefaultBrandColor => BrandColor;

    // None, unless a test gives some.
    public override object? Choices { get; }

    public override SampleState EmptyState(Tenant tenant)
    {
        return Nothing;
    }

    public static string JobKeyOf(string company, string application, string department)
    {
        return $"uxe.{company}.{application}.{department}.{JobName}";
    }

    public override SampleSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
    {
        return new SampleSettings(configuration.Int("appUsage.seats"), configuration.String("company.motto"), null);
    }

    public override SampleSettings ReadSettings(Tenant tenant, ConfigurationReader configuration, IReadOnlyDictionary<string, ConfigurationReader> extras)
    {
        var settings = ReadSettings(tenant, configuration);

        return extras.TryGetValue(JobKeyOf(tenant.Company, tenant.Application, tenant.Department), out var job)
            ? settings with { HangTimeMs = job.Int("job.suspend.hangTimeMs") }
            : settings;
    }

    public override IReadOnlyList<string> ExtraKeys(Tenant tenant)
    {
        return _readsJob ? [JobKeyOf(tenant.Company, tenant.Application, tenant.Department)] : [];
    }

    public override void MapActions(ActionMap<SampleSettings, SampleState> actions)
    {
        actions.Map<SampleRequest>("things", Drop);
        actions.Map("pings", context => context.Done(new SamplePing("pong", null), context.State with { Pings = context.State.Pings + 1 }));
    }

    private static ActionOutcome<SampleState> Drop(ActionContext<SampleSettings, SampleState> context, SampleRequest request)
    {
        return request.Thing switch
        {
            Anvil or Piano => context.Done(
                new SampleDrop(request.Thing, context.Settings.Seats, context.Common.Branding.PrimaryColor, context.Tenant.Department),
                context.State with { Things = [.. context.State.Things, request.Thing] }),
            Safe => context.Refused(SafeRefusal),
            _ => context.Invalid("A thing is an anvil, a piano or a safe."),
        };
    }
}
