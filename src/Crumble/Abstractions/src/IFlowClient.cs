namespace _42.Crumble;

/// <summary>
/// Calls crumbs by their key, without a reference to the library that declares them. The keys of a library are in its
/// generated class <c>CrumbKeys</c>. A crumb runs under the context key of its caller, as it does when it is called
/// through its generated executor.
/// </summary>
/// <remarks>
/// An unknown key gives a <see cref="KeyNotFoundException"/>, and an input or output type that is not the one of the
/// crumb an <see cref="InvalidCastException"/>.
/// </remarks>
public interface IFlowClient
{
    Task ExecuteCrumbAsync(Delegate crumb);

    /// <summary>Runs a crumb without an input. The task ends with the crumb and fails with it. An output is dropped.</summary>
    Task ExecuteCrumbAsync(string crumbKey);

    /// <summary>Runs a crumb with an input. The task ends with the crumb and fails with it. An output is dropped.</summary>
    Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input);

    Task<TOutput> ExecuteCrumbAsync<TOutput>(Delegate crumb);

    /// <summary>Runs a crumb without an input and gives its output.</summary>
    Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey);

    Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(Delegate crumb, TInput input);

    /// <summary>Runs a crumb with an input and gives its output.</summary>
    Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input);

    Task<string> StartCrumbAsync(Delegate crumb);

    /// <summary>
    /// Starts a crumb without an input and does not wait for it: the task ends once the runtime has taken the crumb over.
    /// </summary>
    /// <remarks>
    /// The caller does not learn how the crumb ends. The runtime reports a failure as it does for any crumb, with the
    /// returned id. When the task fails with a <see cref="TimeoutException"/>, it is unknown whether the crumb was started.
    /// </remarks>
    /// <returns>The id of the execution, as the log and the journal write it.</returns>
    Task<string> StartCrumbAsync(string crumbKey);

    Task<string> StartCrumbAsync<TInput>(Delegate crumb, TInput input);

    /// <summary>
    /// Starts a crumb with an input and does not wait for it: the task ends once the runtime has taken the crumb over.
    /// </summary>
    /// <inheritdoc cref="StartCrumbAsync(string)"/>
    Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input);
}
