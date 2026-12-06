using System.Collections.Generic;

namespace _42.Platform.Storyteller;

// The settings of a webhook, replaced as a whole: a member left out takes its default, except the URL, which stays when
// it is left out. Enabling a disabled webhook, or a new URL, clears its failed deliveries and tries the pages that failed
// again at once; a view it no longer takes loses its place.
public record class WebhookUpdate
{
    // A new URL under the rules of WebhookCreate.Url; none keeps the current one.
    public string? Url { get; init; }

    public string? Description { get; init; }

    public IReadOnlyList<string>? Views { get; init; }

    public IReadOnlyList<string>? Types { get; init; }

    public bool IncludeActor { get; init; }

    public bool Enabled { get; init; } = true;
}
