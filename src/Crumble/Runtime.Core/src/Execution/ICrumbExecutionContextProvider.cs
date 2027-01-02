namespace _42.Crumble;

/// <summary>
/// Gives the context that the code runs under. A crumb takes it to read and change its own context, and the calls of crumbs
/// take the key from it.
/// </summary>
/// <remarks>
/// An application that has a key of its own, such as the tenant of a web request, does not implement this interface from
/// nothing. It derives from <see cref="RunningCrumbExecutionContextProvider"/>, or from the provider of its host where crumbs
/// run, and registers the provider before the host. A provider that does not know <see cref="RunningCrumbContext.Current"/>
/// overrules the key of each running crumb and of each event, and nothing reports it.
/// </remarks>
public interface ICrumbExecutionContextProvider
{
    /// <summary>
    /// The key that a crumb called from here runs under. <see langword="null"/> means
    /// <see cref="CrumbExecutionContext.DefaultContextKey"/>.
    /// </summary>
    public string? ContextKey { get; }

    /// <summary>The running context, or a new one where no context is running.</summary>
    public ICrumbExecutionContext GetExecutionContext();
}
