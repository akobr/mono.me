namespace _42.Platform.Exhibition.Apps.Social;

// What ScorpioSlack publishes for the SPA in GET /api/app: the messages that a visitor can post, in the order of the
// application's list.
public sealed record SocialChoices(IReadOnlyList<MessageChoice> Messages);
