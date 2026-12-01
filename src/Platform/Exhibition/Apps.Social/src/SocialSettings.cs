namespace _42.Platform.Exhibition.Apps.Social;

// What ScorpioSlack makes of a tenant's configuration: the channel of the AppUsage, the rules of the workspace, the
// countdown of the Application and what the channel itself adds. A part that the tenant's document does not have is
// null, and absent in the answer: only one of the two channels runs a poll.
public sealed record SocialSettings(
    string? Channel,
    int? Members,
    ChannelSettings? Channels,
    MessageSettings? Messages,
    ModerationSettings? Moderation,
    GifSettings? Gifs,
    CountdownSettings? Countdown,
    IReadOnlyList<string>? Pinned,
    PollSettings? Poll,
    string? Icebreaker,
    ReactionSettings? Reactions,
    string? WelcomeMessage);
