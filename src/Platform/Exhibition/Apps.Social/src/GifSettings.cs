namespace _42.Platform.Exhibition.Apps.Social;

// The GIFs of a channel. Whether there are any, their rating and the favorites come from the workspace
// (social.gifs); the quota is the channel's own, appUsage.teamBuilding.gifQuotaPerDay. The member is "favourites",
// as the document spells it.
public sealed record GifSettings(bool? Enabled, string? Rating, IReadOnlyList<string>? Favourites, int? QuotaPerDay);
