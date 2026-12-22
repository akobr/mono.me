using Orleans;

namespace _42.Crumble;

/// <summary>
/// Starts crumbs from inside a silo. The answer tells the caller that a silo has the start, which the one-way call of
/// the crumb cannot tell: a client that stops, or that reaches no silo, would lose it without a sign.
/// </summary>
public interface ICrumbLauncherGrain : IGrainWithIntegerKey
{
    Task Launch(ICrumbGrain crumb, Guid executionId);

    Task Launch<TInput>(ICrumbGrain<TInput> crumb, TInput input, Guid executionId);
}
