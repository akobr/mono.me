namespace _42.Platform.Storyteller.ChangeEvents;

// The settings of a webhook after WebhookRules: a trimmed URL (null when an update keeps the current one), the views and
// types once each.
public sealed record class WebhookSettings(
    string? Url,
    string? Description,
    IReadOnlyList<string> Views,
    IReadOnlyList<string> Types,
    bool IncludeActor,
    bool Enabled);
