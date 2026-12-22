using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Orleans;
using Orleans.Runtime;

namespace _42.Crumble;

/// <summary>
/// Gets the grain that runs a crumb. This is the only place that decides its key, so the generated executors and
/// <see cref="OrleansFlowClient"/> reach the same activation: the grain interface stands for the crumb, and the grain
/// key is the context key of the caller, or <c>"default"</c> without one.
/// </summary>
/// <remarks>
/// Orleans reads the attributes of a grain interface each time it gets a grain by it. The two ids it finds are
/// remembered here, for each factory, because they belong to the grains of one cluster. An id is remembered only once
/// Orleans has found the grain, and stays as long as the factory: a client that runs on while the grain class of a crumb
/// is renamed in the silos has to restart.
/// </remarks>
public static class CrumbGrainFactoryExtensions
{
    private const string DefaultContextKey = "default";

    private static readonly ConditionalWeakTable<IGrainFactory, ConcurrentDictionary<Type, GrainIds>> KnownGrains = new();

    /// <summary>Gets the grain of a crumb by its generated interface.</summary>
    /// <param name="factory">The grain factory of the silo or the client.</param>
    /// <param name="contextProvider">Gives the context key of the caller. <see langword="null"/> means <c>"default"</c>.</param>
    public static TGrain GetCrumbGrain<TGrain>(this IGrainFactory factory, ICrumbExecutionContextProvider? contextProvider)
        where TGrain : class, IGrainWithStringKey
    {
        ArgumentNullException.ThrowIfNull(factory);

        var contextKey = GetContextKey(contextProvider);
        var known = KnownGrains.GetValue(factory, static _ => new());

        return known.TryGetValue(typeof(TGrain), out var ids)
            ? (TGrain)factory.GetGrain(GrainId.Create(ids.Type, contextKey), ids.InterfaceType)
            : Remember(known, typeof(TGrain), factory.GetGrain<TGrain>(contextKey));
    }

    /// <summary>Gets the grain of a crumb by its generated interface, when that is known only at run time.</summary>
    /// <param name="factory">The grain factory of the silo or the client.</param>
    /// <param name="grainInterfaceType">The generated interface of the grain.</param>
    /// <param name="contextProvider">Gives the context key of the caller. <see langword="null"/> means <c>"default"</c>.</param>
    public static IAddressable GetCrumbGrain(this IGrainFactory factory, Type grainInterfaceType, ICrumbExecutionContextProvider? contextProvider)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(grainInterfaceType);

        var contextKey = GetContextKey(contextProvider);
        var known = KnownGrains.GetValue(factory, static _ => new());

        return known.TryGetValue(grainInterfaceType, out var ids)
            ? factory.GetGrain(GrainId.Create(ids.Type, contextKey), ids.InterfaceType)
            : Remember(known, grainInterfaceType, factory.GetGrain(grainInterfaceType, contextKey));
    }

    private static string GetContextKey(ICrumbExecutionContextProvider? contextProvider)
    {
        return contextProvider?.ContextKey ?? DefaultContextKey;
    }

    private static TGrain Remember<TGrain>(ConcurrentDictionary<Type, GrainIds> known, Type grainInterfaceType, TGrain grain)
        where TGrain : class, IAddressable
    {
        // a factory of a test gives something else, which has no ids
        if (grain is GrainReference reference)
        {
            known.TryAdd(grainInterfaceType, new GrainIds(reference.GrainId.Type, reference.InterfaceType));
        }

        return grain;
    }

    private readonly record struct GrainIds(GrainType Type, GrainInterfaceType InterfaceType);
}
