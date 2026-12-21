using Orleans;
using Orleans.Runtime;

namespace _42.Crumble;

/// <summary>
/// Gives each grain call that a running crumb makes the flags and properties its context has when the call is made.
/// </summary>
/// <remarks>
/// A context writes each change of its flags and properties to Orleans' <see cref="RequestContext"/> of the flow that
/// makes the change, and the request context travels with the calls of that flow. A change made in another flow, such as
/// an awaited method that changes the context after an await of its own, stays in that flow. So, while a crumb runs, the
/// filter writes its context into the request context of each call again, in a method of its own: what it writes is
/// sent with the call and does not stay in the crumb's flow.
/// </remarks>
internal sealed class RunningCrumbContextCallFilter : IOutgoingGrainCallFilter
{
    public Task Invoke(IOutgoingGrainCallContext context)
    {
        var running = RunningCrumbContext.Current;
        return running is null ? context.Invoke() : InvokeWithContext(context, running);
    }

    private static async Task InvokeWithContext(IOutgoingGrainCallContext call, ICrumbExecutionContext running)
    {
        OrleansCrumbExecutionContext.WriteToRequestContext(running);
        await call.Invoke();
    }
}
