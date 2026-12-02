namespace _42.Platform.Exhibition.Apps.Social;

// The five messages of ScorpioSlack. A visitor posts one by its id, so nothing a visitor writes ever reaches a
// channel. One of them is rude, the way a cartoon is rude, for the profanity filter to work on; the last one is long,
// for a workspace that sets a short messages.maxLength.
internal static class CannedMessages
{
    public const string Cookies = "cookies";
    public const string Hammock = "hammock";
    public const string Cupholders = "cupholders";
    public const string Submarine = "submarine";
    public const string Monologue = "monologue";

    public static IReadOnlyList<CannedMessage> All { get; } =
    [
        new(Cookies, "Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two."),
        new(Hammock, "Has anyone seen my hammock? It was next to the reactor before the test launch."),
        new(Cupholders, "Friendly reminder: the doomsday device has three cupholders. The spec says four."),
        new(Submarine, "Which nincompoop parked a submarine in my spot again?"),
        new(
            Monologue,
            "Before the stand-up, a few words. People said you cannot run a global empire from a volcano. They said the monorail was a toy "
            + "and the hammocks were a phase. Look around. The monorail is on time, the hammocks are full, and the United Nations has 72 hours "
            + "to answer. So thank you, all of you. Now, who wants to see the new launch button? It is a very friendly red."),
    ];

    // The message with exactly this id, or null: for no id, and for anything that is not on the list.
    public static CannedMessage? Find(string? id)
    {
        return All.FirstOrDefault(message => string.Equals(message.Id, id, StringComparison.Ordinal));
    }
}
