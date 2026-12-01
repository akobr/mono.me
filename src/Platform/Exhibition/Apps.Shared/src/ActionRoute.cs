using Microsoft.AspNetCore.Http;

namespace _42.Platform.Exhibition.Apps.Shared;

// One mapped action: its name in the route, and how a request becomes the function to run. Bind reads the input of
// the request and answers the action over it, or null for an input that cannot be read.
internal sealed record ActionRoute<TSettings, TState>(
    string Name,
    Func<HttpContext, Task<Func<ActionContext<TSettings, TState>, ActionOutcome<TState>>?>> Bind)
    where TSettings : class
    where TState : class;
