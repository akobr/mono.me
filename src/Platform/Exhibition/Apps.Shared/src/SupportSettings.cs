namespace _42.Platform.Exhibition.Apps.Shared;

// The support of the Solution: solution.supportTier and solution.sla.responseMinutes of the tenant's document.
public sealed record SupportSettings(string? Tier, int? ResponseMinutes);
