namespace _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;

// One HTTP function: its family (a group of routes of one kind of resource), what decides its tenant, and whether a machine
// may call it. Body is the JSON a request needs to get past the function's own input checks; {organization}, {project} and
// {key} stand for the tenant the request names.
public sealed record TenantRoute(string Function, string Family, TenantGate Gate, TenantAddress Address, bool UsersOnly = false)
{
    public string? Body { get; init; }

    public string ContentType { get; init; } = "application/json";

    // The answer of the control on A when the request reaches no service: the function's own input check (400) or its own
    // read past the gate (404) refuses the representative request. Null: the control must reach a service.
    public int? ControlStatus { get; init; }

    // The query of the request; {organization}, {project}, {key} and {view} stand for the tenant the request names, as in
    // Body.
    public IReadOnlyDictionary<string, string> Query { get; init; } = new Dictionary<string, string>();

    // The view of the route instead of the world's default, for a function that refuses default after the gate (the
    // lifecycle of a view).
    public string? View { get; init; }

    // No actor may call the function for the person (ActorRefusedOperations): the delegated user of A is refused too, with
    // 403 ActorRestricted and nothing reached.
    public bool ActorsRefused { get; init; }

    // The Owner of an organization manages every project in it (the lifecycle of an access point, spec 424-390, decision
    // 2), also one the store doesn't have: a key of a project in A ("a project named B in A") is A's own, and its request
    // gets past the gate as the control does.
    public bool OrganizationOwnersManageProjects { get; init; }

    public override string ToString() => Function;
}
