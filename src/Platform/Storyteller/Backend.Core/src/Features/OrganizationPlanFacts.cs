namespace _42.Platform.Storyteller.Features;

// What the access point of an organization says about its plan. Type: one of OrganizationTypes. CreatedAt: null for an
// organization that was created before this was kept.
public sealed record OrganizationPlanFacts(
    string Type,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? TypeChangedAt = null,
    OrganizationPlanRecord? Record = null)
{
    // The version of the access point that was read, for the write of the record.
    public string? ETag { get; init; }
}
