using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.ChangeEvents;

// The signing secret before a rotation, protected under the identity of its own version, and the end of its grace.
public sealed record class WebhookPreviousSecret
{
    public required StoredValue Value { get; init; }

    public required ulong Version { get; init; }

    public required DateTimeOffset ValidUntil { get; init; }
}
