namespace _42.Platform.Exhibition.Apps.Social;

// social.messages: how long a message may be, and for how many minutes its author may still change it.
public sealed record MessageSettings(int? MaxLength, int? EditWindowMinutes);
