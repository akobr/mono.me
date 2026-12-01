namespace _42.Platform.Exhibition.Apps.Social;

// social.channels: the channels that everybody of the workspace is in from the first day.
public sealed record ChannelSettings(IReadOnlyList<string> Defaults);
