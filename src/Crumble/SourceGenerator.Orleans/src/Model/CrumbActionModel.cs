namespace _42.Crumble.SourceGenerator.Model;

internal sealed record CrumbActionModel(
    CrumbActionType Type,
    string? ContextKey = null,
    string? Filter = null,
    string? Cron = null,
    string? TimeZone = null);
