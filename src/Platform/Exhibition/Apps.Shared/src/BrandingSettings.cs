namespace _42.Platform.Exhibition.Apps.Shared;

// The brand of the tenant's Company: branding.* of its document. The color is always #RRGGBB: the document's, or the
// application's own when the document has none or has something else.
public sealed record BrandingSettings(string PrimaryColor, string? Tagline);
