namespace _42.Crumble;

/// <summary>
/// Calls crumbs by their key, so the calling code needs no reference to the library that declares them. The host it runs
/// in does, also a host that only calls crumbs: it registers them with the generated <c>AddCrumbs()</c> of that library.
/// The keys of a library are in its generated class <c>CrumbKeys</c>. A crumb runs under the context key of its caller,
/// as it does when it is called through its generated executor.
/// </summary>
/// <remarks>
/// A key that is not registered on this host gives a <see cref="KeyNotFoundException"/>, and a type that does not fit the
/// crumb an <see cref="InvalidCastException"/>. An input fits when it is of the type that the crumb takes, or of a class
/// that derives from it or implements it. An output fits only when it is of the same type.
/// </remarks>
public interface IFlowClient
{
    /// <summary>Runs a crumb without an input. The task ends with the crumb and fails with it. An output is dropped.</summary>
    Task ExecuteCrumbAsync(string crumbKey);

    /// <summary>Runs a crumb with an input. The task ends with the crumb and fails with it. An output is dropped.</summary>
    Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input);

    /// <summary>Runs a crumb without an input and gives its output.</summary>
    Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey);

    /// <summary>Runs a crumb with an input and gives its output.</summary>
    Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input);

    /// <summary>
    /// Starts a crumb without an input and does not wait for it: the task ends once the runtime has taken the crumb over.
    /// </summary>
    /// <remarks>
    /// The caller does not learn how the crumb ends. The runtime reports a failure as it does for any crumb, with the
    /// returned id. When the task fails with a <see cref="TimeoutException"/>, it is unknown whether the crumb was started.
    /// A start is kept in memory only: when its host crashes, or the last host stops, a crumb that has not run yet is lost.
    /// </remarks>
    /// <returns>The id of the execution, as the log and the journal write it.</returns>
    Task<string> StartCrumbAsync(string crumbKey);

    /// <summary>
    /// Starts a crumb with an input and does not wait for it: the task ends once the runtime has taken the crumb over.
    /// </summary>
    /// <inheritdoc cref="StartCrumbAsync(string)"/>
    Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input);
}
