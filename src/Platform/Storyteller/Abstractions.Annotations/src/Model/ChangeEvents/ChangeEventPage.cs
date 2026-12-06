using System.Collections.Generic;

namespace _42.Platform.Storyteller;

// One answer of the watch of a view's change events: the events in the order of the view's log, and the token to send
// back for the next ones. The token moves over every event the watch considered, also those the caller's types or
// restriction left out, so an empty page can carry a new token.
public record class ChangeEventPage
{
    public IReadOnlyList<ChangeCloudEvent> Events { get; init; } = [];

    // Opaque: send it back as resumeToken.
    public required string ResumeToken { get; init; }
}
