namespace _42.Crumble;

public record ActionModel<TAction, TInput>
    where TAction : ActionAttribute
{
    public required string CrumbKey { get; init; }

    /// <summary>Whether the crumb has <see cref="CrumbAttribute.IsSingleAndSynchronized"/>.</summary>
    public bool IsSingleAndSynchronized { get; init; }

    public TAction Action { get; init; }

    public Func<IServiceProvider, TInput, Task> Executor { get; init; }
}
