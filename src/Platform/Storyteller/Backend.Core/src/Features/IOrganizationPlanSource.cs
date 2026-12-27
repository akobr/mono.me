using System.Text.Json;

namespace _42.Platform.Storyteller.Features;

// Where the plans are stored. A read that fails throws; what doesn't exist is null.
public interface IOrganizationPlanSource
{
    // The configuration of rst.storyteller, the annotation's own content only: inherited values would let a change
    // somewhere else in the project change the plans.
    Task<PlanDocument?> ReadDefinitionsAsync(CancellationToken cancellationToken = default);

    // The same of usg.{organization}.storyteller.
    Task<PlanDocument?> ReadSubscriptionAsync(string organization, CancellationToken cancellationToken = default);

    // Null when there is no such organization.
    Task<OrganizationPlanFacts?> ReadOrganizationAsync(string organization, CancellationToken cancellationToken = default);

    // Keeps the record on the organization that was read; false when somebody changed the organization meanwhile.
    Task<bool> TrySaveRecordAsync(string organization, OrganizationPlanFacts facts, OrganizationPlanRecord record, CancellationToken cancellationToken = default);
}

public sealed record PlanDocument(JsonElement Content, DateTimeOffset? ModifiedAt);
