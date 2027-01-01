namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>What a crumb saw of its context. The model of a user has no attribute of a host.</summary>
public record ContextReport(Guid Id, string ContextKey, string[] Flags, Dictionary<string, object> Properties)
{
    public static ContextReport Of(ICrumbExecutionContextProvider provider)
    {
        var context = provider.GetExecutionContext();
        return new ContextReport(context.Id, context.ContextKey, [.. context.Flags.Order()], new(context.Properties));
    }
}
