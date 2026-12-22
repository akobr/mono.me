using Orleans;

namespace _42.Crumble;

/// <summary>
/// Calls crumbs of an Orleans cluster by their key. The call runs under the context key of the caller, as a call through
/// a generated executor does, see <see cref="CrumbGrainFactoryExtensions"/>.
/// </summary>
/// <param name="factory">The grain factory of the silo or the client.</param>
/// <param name="register">Knows the grain interface of each crumb key.</param>
/// <param name="contextProvider">Gives the context key of the caller. <see langword="null"/> means <c>"default"</c>.</param>
public class OrleansFlowClient(
    IGrainFactory factory,
    ICrumbToGrainProvider register,
    ICrumbExecutionContextProvider? contextProvider = null) : IFlowClient
{
    public Task ExecuteCrumbAsync(Delegate crumb)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        return ExecuteCrumbAsync(crumb.Method.GetCrumbKey());
    }

    public Task ExecuteCrumbAsync(string crumbKey)
    {
        return GetGrain<ICrumbGrain>(crumbKey).ExecuteCrumb();
    }

    public Task<TOutput> ExecuteCrumbAsync<TOutput>(Delegate crumb)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        return ExecuteCrumbAsync<TOutput>(crumb.Method.GetCrumbKey());
    }

    public Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey)
    {
        return GetGrain<ICrumbGrainWithOutput<TOutput>>(crumbKey).ExecuteCrumb();
    }

    public Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(Delegate crumb, TInput input)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        return ExecuteCrumbAsync<TInput, TOutput>(crumb.Method.GetCrumbKey(), input);
    }

    public Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input)
    {
        return GetGrain<ICrumbGrainWithOutput<TOutput, TInput>>(crumbKey).ExecuteCrumb(input);
    }

    public string StartCrumb(Delegate crumb)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        return StartCrumb(crumb.Method.GetCrumbKey());
    }

    public string StartCrumb(string crumbKey)
    {
        GetGrain<ICrumbGrain>(crumbKey).ExecuteCrumb();
        return Guid.CreateVersion7().ToString("N");
    }

    public string StartCrumb<TInput>(Delegate crumb, TInput input)
    {
        ArgumentNullException.ThrowIfNull(crumb);
        return StartCrumb(crumb.Method.GetCrumbKey(), input);
    }

    public string StartCrumb<TInput>(string crumbKey, TInput input)
    {
        GetGrain<ICrumbGrain<TInput>>(crumbKey).ExecuteCrumb(input);
        return Guid.CreateVersion7().ToString("N");
    }

    private TContract GetGrain<TContract>(string crumbKey)
        where TContract : class
    {
        ArgumentNullException.ThrowIfNull(crumbKey);

        if (!register.TryGetCrumbTypeByKey(crumbKey, out var grainInterfaceType))
        {
            throw new KeyNotFoundException(
                $"No crumb is registered under the key '{crumbKey}'. Call the generated AddCrumbs() of the library that declares the crumb, on this host too.");
        }

        return factory.GetCrumbGrain(grainInterfaceType, contextProvider) as TContract
               ?? throw new InvalidCastException(
                   $"The crumb '{crumbKey}' does not take this input or does not return this output: its grain {grainInterfaceType} is not a {typeof(TContract)}.");
    }
}
