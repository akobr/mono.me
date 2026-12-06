using System.Collections.Generic;

namespace _42.Platform.Storyteller;

// A new webhook of a project's change events.
public record class WebhookCreate
{
    // Where the events are posted: an absolute https URL on port 443 with a DNS host, without user information or a
    // fragment, at most 2,048 characters. Write-only: no answer of the API shows it again.
    public required string Url { get; init; }

    public string? Description { get; init; }

    // The views whose events it receives; none for every view.
    public IReadOnlyList<string>? Views { get; init; }

    // Kinds (annotation, configuration, keyvalue) or short types (configuration.changed) as the types of the watch;
    // none for every type.
    public IReadOnlyList<string>? Types { get; init; }

    // Whether its events name who made the change.
    public bool IncludeActor { get; init; }

    public bool Enabled { get; init; } = true;
}
