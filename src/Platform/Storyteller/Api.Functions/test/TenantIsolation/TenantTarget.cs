using _42.Platform.Storyteller.Api.Security;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;

// The tenant a request names: the organization, project and view of its route, the access point key of a {key} route
// or of a body.
public sealed record TenantTarget(string Label, string Organization, string Project, string Key, string View = TenantWorld.View)
{
    // The value of a name parameter of a route; the second view of the view diff is always a valid one.
    public string ValueOf(string parameter)
    {
        return parameter switch
        {
            RouteNames.Organization => Organization,
            RouteNames.Project => Project,
            RouteNames.View => View,
            RouteNames.ViewTo => TenantPipeline.ViewTo,
            _ => throw new ArgumentOutOfRangeException(nameof(parameter), parameter, "Not a name parameter."),
        };
    }

    // The view a request to the function names: the function's own instead of the world's default one (TenantRoute.View).
    public string ViewOn(TenantRoute route)
    {
        return View == TenantWorld.View ? route.View ?? View : View;
    }

    // True when the route of the function names something that is not a name (424-241): the request is refused with
    // 400 InvalidName before any credential or service.
    public bool IsRefusedByNameOn(TenantRoute route)
    {
        return RouteNames.Of(route.Function).Any(parameter => !RouteNames.IsValid(parameter, ValueOf(parameter)));
    }

    public override string ToString() => Label;
}
