namespace _42.Platform.Exhibition.Apps.Social;

// A message as the visitor's state keeps it: the id of the canned message, its text as the channel shows it, and
// whether the profanity filter masked a word of it.
public sealed record Message(string Id, string Text, bool Masked, DateTimeOffset At);
