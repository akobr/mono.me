namespace _42.Platform.Exhibition.Apps.Social;

// A posted message: its text as the channel shows it, and what the tenant's configuration decided for it. The channel
// and the reaction are absent where the tenant's document has none.
public sealed record MessageResult(string Id, string Text, bool Masked, string? Channel, string? Reaction);
