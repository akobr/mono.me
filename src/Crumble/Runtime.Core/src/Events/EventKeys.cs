namespace _42.Crumble;

/// <summary>Which event started a chain of crumbs.</summary>
public static class EventKeys
{
    /// <summary>The type of a time event.</summary>
    public const string Time = "time";

    /// <summary>The type of a message event.</summary>
    public const string Message = "message";

    /// <summary>The type of a volume event.</summary>
    public const string Volume = "volume";

    /// <summary>The queue of a <see cref="MessageEventAttribute"/> that names none.</summary>
    public const string DefaultQueueKey = "messages";

    /// <summary>
    /// The property of an execution context with the type of the event. What starts the crumb sets it, and it travels along
    /// the chain of crumbs.
    /// </summary>
    public const string TypePropertyName = "#Crumble.Exec.EventType";

    /// <summary>The property of an execution context that says which event of its type it was.</summary>
    public const string IdPropertyName = "#Crumble.Exec.EventId";

    /// <summary>
    /// Names the event that starts a crumb. Make <paramref name="context"/> the running one afterwards, with
    /// <see cref="RunningCrumbContext.Enter"/>, and start the crumb there.
    /// </summary>
    /// <param name="context">The context that the crumb starts with.</param>
    /// <param name="type">The type of the event, such as <see cref="Time"/>.</param>
    /// <param name="source">Where the event comes from, such as a queue.</param>
    /// <param name="id">What identifies the event in its source, such as the id of a message.</param>
    public static void SetEvent(this ICrumbExecutionContext context, string type, string source, string id)
    {
        context.Properties[TypePropertyName] = type;
        context.Properties[IdPropertyName] = $"{source}/{id}";
    }
}
