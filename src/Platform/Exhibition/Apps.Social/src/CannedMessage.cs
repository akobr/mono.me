namespace _42.Platform.Exhibition.Apps.Social;

// One of the messages that a visitor can post. A visitor picks it by its id and never writes a text.
internal sealed record CannedMessage(string Id, string Text);
