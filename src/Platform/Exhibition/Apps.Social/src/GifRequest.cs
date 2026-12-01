namespace _42.Platform.Exhibition.Apps.Social;

// The input of POST /api/tenants/{key}/gifs: one of gifs.favourites of the tenant's settings.
public sealed record GifRequest(string? Gif);
