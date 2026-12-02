namespace _42.Platform.Exhibition.Apps.Shared;

// One application of the exhibition, as it describes itself: its name, what it makes of a tenant's configuration, the
// state of a visitor, and its actions. Everything else (the platform, the tenants, the snapshots, the sessions, the
// endpoints and their errors) is builder.AddExhibitionApp(app) and app.UseExhibitionApp().
//
// TSettings is a record of what the application reads from a tenant's document. A member that does not apply to a
// tenant is null, and is then absent in the answer. TState is an immutable record of what a visitor did in a tenant:
// an action answers a new one and never changes the one it got.
public abstract class ExhibitionApp<TSettings, TState>
    where TSettings : class
    where TState : class
{
    // The short name of the service, as crm. It is the app of GET /.
    public abstract string Name { get; }

    // The name of the Solution, rst.{solution}, whose AppUsages are the tenants. The application's name by default.
    public virtual string Solution => Name;

    // #RRGGBB, for a tenant whose document has no brand color or has something that is no color.
    public abstract string DefaultBrandColor { get; }

    // The fixed lists that a visitor picks from and only the application knows, as the canned messages of social: an
    // object of the application's own shape, the "choices" of GET /api/app. So the SPA keeps no copy of a list. Null
    // for an application without such a list, and the answer then has no such member. Read once, when the application
    // is registered: the choices depend on no tenant, no configuration and no visitor.
    public virtual object? Choices => null;

    // The state of a visitor who did nothing yet in the tenant: what a read answers before the visitor's first action,
    // and what that action starts from. The same for every such visitor, so it never changes.
    public abstract TState EmptyState(Tenant tenant);

    // What the application makes of a tenant's resolved document. The reader never throws; neither must this.
    public abstract TSettings ReadSettings(Tenant tenant, ConfigurationReader configuration);

    // The same for an application that reads more documents for a tenant (ExtraKeys): each one by its key, with an
    // empty reader for a document that could not be read.
    public virtual TSettings ReadSettings(Tenant tenant, ConfigurationReader configuration, IReadOnlyDictionary<string, ConfigurationReader> extras)
    {
        return ReadSettings(tenant, configuration);
    }

    // The annotation keys of the other documents that the application reads for a tenant, as the JobInstance of cad.
    // They are read by the rules of the tenants' own: at the pace of the interval, and stale after a failure.
    public virtual IReadOnlyList<string> ExtraKeys(Tenant tenant)
    {
        return [];
    }

    // The actions: POST /api/tenants/{key}/{name}.
    public abstract void MapActions(ActionMap<TSettings, TState> actions);
}
