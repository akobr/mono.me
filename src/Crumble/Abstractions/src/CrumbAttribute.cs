namespace _42.Crumble;

/// <summary>
/// Makes a method a crumb: a piece of background work that the source generator of a host turns into code of that host.
/// It has to be a public or internal instance method of a public class, and takes at most one parameter, the input.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class CrumbAttribute : Attribute
{
    /// <summary>
    /// The name of the crumb for <see cref="IFlowClient"/>, the log and the journal. It has to be unique in an
    /// application. Without one, the key is made of the class and the method, and is in the generated class
    /// <c>CrumbKeys</c>.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Whether the calls of the crumb run one after the other for each context key. Without it they can run at the same
    /// time. How far the promise reaches depends on the host: on Orleans it is the whole cluster.
    /// </summary>
    /// <remarks>
    /// A synchronised crumb with a <see cref="VolumeEventAttribute"/> starts for changed entities too, others only for new
    /// ones.
    /// </remarks>
    public bool IsSingleAndSynchronized { get; set; }
}
