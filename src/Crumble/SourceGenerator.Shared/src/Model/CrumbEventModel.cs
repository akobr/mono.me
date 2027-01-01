namespace _42.Crumble.SourceGenerator.Model;

internal sealed record CrumbEventModel(
    CrumbEventType Type,
    string? ContextKey = null,
    string? Filter = null,
    string? Cron = null,
    string? TimeZone = null);
