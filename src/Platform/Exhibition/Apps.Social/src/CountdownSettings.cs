namespace _42.Platform.Exhibition.Apps.Social;

// social.countdown of ScorpioSlack: a template on the Application, with the target from a key/value pair. EndsAt is
// the time as the document writes it. The template sets it seven days from the read, so it moves with every read and
// says nothing about a change.
public sealed record CountdownSettings(string? Title, string? EndsAt, string? Message);
