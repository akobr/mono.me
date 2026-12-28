using _42.Monorepo.Cli.Triggers.Ranges;

namespace _42.Monorepo.Cli.Triggers.Planning;

public sealed record PlanContext(TriggerKind Kind)
{
    public string? Source { get; init; }

    public string? Target { get; init; }

    public string? Branch { get; init; }

    public bool Local { get; init; }

    public static PlanContext Create(TriggerContext context)
    {
        return new PlanContext(context.Kind)
        {
            Source = context.Source,
            Target = context.Target,
            Branch = context.Branch,
            Local = context.IsLocal,
        };
    }
}
