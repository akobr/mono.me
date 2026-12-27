using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Features;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

public record class AccessPointEntity
{
    // The partition of core with the access points, and the prefix of their ids ("apt.{organization}[.{project}]").
    public const string Partition = "access";
    public const string IdPrefix = "apt.";

    public string PartitionKey => Partition;

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public string Id => $"{IdPrefix}{Key}";

    public required string Key { get; init; }

    public required Dictionary<string, AccountRole> AccessMap { get; init; } = new();

    // Of an organization only, absent for a project. The type (OrganizationTypes): absent for an organization created
    // before the types, which is commercial. A string, so an older API still reads the document.
    public string? Type { get; init; }

    // When the type was changed last; absent while the organization has the type it was created with.
    public DateTimeOffset? TypeChangedAt { get; init; }

    // The account whose one personal organization this is; absent for a commercial one.
    public string? PersonalAccountId { get; init; }

    // The last known plan of the organization (IOrganizationPlans); absent until something asked for its plan.
    public OrganizationPlanRecord? Plan { get; init; }

    public MachineAuthenticationPolicy? MachineAuthentication { get; init; }

    // The key/value policy of a project; null means the defaults.
    public KeyValuePolicy? KeyValues { get; init; }

    // The description of a project; absent for an organization and in documents stored before descriptions.
    public string? Description { get; init; }

    // The settings of a project (IProjectSettingsService); absent for an organization and until the first settings write,
    // which the readers take as the defaults.
    public ProjectSettingsEntity? Settings { get; init; }

    // The deletion stamp: set while the organization or project is deleted, kept on the stub a purge leaves. An
    // organization's deletion stamps only its own point, so every reader checks the organization's point first.
    public AccessPointDeletionEntity? Deletion { get; init; }

    // A project's deleted views by name, until each is restored or its purge ends.
    public Dictionary<string, ViewDeletionEntity>? DeletedViews { get; init; }

    // When the point was created; absent on points created before it was recorded. A new target of a purged name has a
    // later one, which tells its data and audit trail from its predecessor's, and a plan of an organization that was
    // assigned to its predecessor.
    public DateTimeOffset? CreatedAt { get; init; }

    // A project's instance (12 hex characters), set when it is created: a project of a purged name gets another one,
    // and so other key-encryption keys. Absent on organizations and on projects created before instances.
    public string? Instance { get; init; }

    // Set only on the stub a purge leaves, so Cosmos DB removes it and frees the name (DeletionTiming.NameRelease).
    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public int? TimeToLiveInSeconds { get; init; }
}
