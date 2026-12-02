namespace _42.Platform.Exhibition.Apps.Social;

// What a visitor did in a channel: the last twenty messages, the oldest first, the GIFs posted, and the vote. "Today"
// is the session: it ends twenty minutes after the visitor's last action, long before midnight matters.
public sealed record SocialState(IReadOnlyList<Message> Messages, int GifsToday, Votes Votes);
