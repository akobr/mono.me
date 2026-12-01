namespace _42.Platform.Exhibition.Apps.Social;

// The input of POST /api/tenants/{key}/poll-votes: the option, a or b.
public sealed record PollVoteRequest(string? Option);
