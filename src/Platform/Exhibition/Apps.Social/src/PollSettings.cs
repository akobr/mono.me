namespace _42.Platform.Exhibition.Apps.Social;

// social.polls of a channel that runs a poll. The options are always a and b: the question names them.
public sealed record PollSettings(bool? Enabled, string? Question);
