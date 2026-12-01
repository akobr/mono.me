using Microsoft.AspNetCore.Routing;

namespace _42.Platform.Exhibition.Apps.Shared;

// The endpoints of the registered application, without its types of settings and state.
internal interface IAppEndpoints
{
    void Map(IEndpointRouteBuilder endpoints);
}
