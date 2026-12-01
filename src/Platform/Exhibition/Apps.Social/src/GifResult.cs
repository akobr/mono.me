namespace _42.Platform.Exhibition.Apps.Social;

// A posted GIF, and where the session stands with the channel's quota. The quota and what remains of it are absent
// for a channel without one.
public sealed record GifResult(string Gif, string? Rating, int PostedToday, int? QuotaPerDay, int? Remaining);
