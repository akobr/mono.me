namespace _42.Crumble;

/// <summary>
/// Runs the crumb for each message of a queue. The crumb takes a <see cref="MessageModel"/>, or a <see cref="string"/> for
/// only the text.
/// </summary>
/// <remarks>
/// The message is done when all crumbs of its queue have succeeded. After a failure it comes again, and a crumb that had
/// succeeded can then run again too.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class MessageEventAttribute : EventAttribute
{
    /// <summary>The name of the queue. Without one it is <c>messages</c>.</summary>
    public string? QueueKey { get; set; }
}
