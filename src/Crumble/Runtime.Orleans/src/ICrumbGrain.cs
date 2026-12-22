using Orleans;
using Orleans.Concurrency;

namespace _42.Crumble;

/// <summary>The grain of a crumb without an input. Its key is the context key the crumb runs under.</summary>
public interface ICrumbGrain : IGrainWithStringKey
{
    /// <summary>Runs the crumb. The task ends with it.</summary>
    Task ExecuteCrumb();

    /// <summary>
    /// Runs the crumb as the execution <paramref name="executionId"/>, and tells the caller nothing about it, not even
    /// that a silo got the call: <see cref="ICrumbLauncherGrain"/> sends it from inside a silo.
    /// </summary>
    /// <remarks>
    /// One-way, because Orleans drops an ordinary call that waits longer than the response timeout for its turn.
    /// </remarks>
    [OneWay]
    Task StartCrumb(Guid executionId);
}

/// <summary>The grain of a crumb with an input. Its key is the context key the crumb runs under.</summary>
/// <typeparam name="TInput">The type of the input.</typeparam>
public interface ICrumbGrain<in TInput> : IGrainWithStringKey
{
    /// <inheritdoc cref="ICrumbGrain.ExecuteCrumb"/>
    Task ExecuteCrumb(TInput input);

    /// <inheritdoc cref="ICrumbGrain.StartCrumb"/>
    [OneWay]
    Task StartCrumb(TInput input, Guid executionId);
}
