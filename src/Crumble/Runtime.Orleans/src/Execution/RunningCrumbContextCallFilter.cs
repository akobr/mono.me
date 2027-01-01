using Orleans;
using Orleans.Runtime;

namespace _42.Crumble;

/// <summary>
/// Gives each grain call the flags and properties that the running context has when the call is made.
/// </summary>
/// <remarks>
/// <para>
/// The running context is the one of a crumb, of an event, or of an application that entered it. A
/// <see cref="CrumbExecutionContext"/> reaches the called crumb only by this filter.
/// </para>
/// <para>
/// An <see cref="OrleansCrumbExecutionContext"/> also writes each change to Orleans' <see cref="RequestContext"/> itself, but
/// only in the flow that makes the change. A change made in another flow, such as an awaited method that changes the context
/// after an await of its own, stays in that flow. So the filter writes the context into the request context of each call again.
/// </para>
/// <para>
/// It does so in a method of its own: what it writes is sent with the call and does not stay in the flow of the caller.
/// </para>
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
