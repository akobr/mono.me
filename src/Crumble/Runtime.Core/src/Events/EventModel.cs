namespace _42.Crumble;

public record EventModel<TEvent, TInput>
    where TEvent : EventAttribute
{
    public required string CrumbKey { get; init; }

    /// <summary>Whether the crumb has <see cref="CrumbAttribute.IsSingleAndSynchronized"/>.</summary>
    public bool IsSingleAndSynchronized { get; init; }

    public required TEvent Event { get; init; }

    public required Func<IServiceProvider, TInput, Task> Executor { get; init; }
}
