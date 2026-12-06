using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

// The job of one deletion: id "del.{DeletionId}" in the partition access of core, next to the access point it stamps,
// so the delete, the restore and the end of the purge are one transactional batch with the point and the audit record.
// It lives without a ttl while it is open; once it is terminal (Purged, Restored) it stays as a receipt for
// DeletionTiming.ReceiptTimeToLive. Queries select jobs by STARTSWITH(c.id, 'del.') AND IS_DEFINED(c.DeletionId) AND
// IS_DEFINED(c.Status).
public record class DeletionEntity
{
    public const string Partition = AccessPointEntity.Partition;
    public const string IdPrefix = "del.";

    public string PartitionKey => Partition;

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public string Id => GetId(DeletionId);

    // Guid v7 ("N").
    public required string DeletionId { get; init; }

    public required DeletionTargetKind Kind { get; init; }

    public required string Organization { get; init; }

    // The project of a project's or a view's deletion.
    public string? Project { get; init; }

    // The view of a view's deletion.
    public string? View { get; init; }

    // The access point the deletion stamps: the organization's or the project's key, the project's key for a view.
    public required string Key { get; init; }

    // The identity of the deleted point (for a view its project's), so a receipt is never shown to the owners of a
    // later target of the same name. Absent for a point created before they were recorded.
    public DateTimeOffset? TargetCreatedAt { get; init; }

    public string? TargetInstance { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    public required DeletionStatus Status { get; init; }

    // The stage the purge runs or resumes at.
    public DeletionStage Stage { get; init; }

    // The stage's position, for example the index of the next project of an organization.
    public string? Cursor { get; init; }

    // An organization: the project keys found at the delete, and again when the purge starts.
    public List<string>? Projects { get; init; }

    // A view: it had a registration when it was deleted.
    public bool? WasRegistered { get; init; }

    public DateTimeOffset? PurgeRequestedAt { get; init; }

    public AuditActor? PurgeRequestedBy { get; init; }

    public DateTimeOffset? RestoredAt { get; init; }

    public AuditActor? RestoredBy { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    // Failed attempts in a row; a run that saves progress resets it.
    public int Attempts { get; init; }

    // No secrets, at most 500 characters.
    public string? LastError { get; init; }

    // When the worker may take the job: the end of the settling time or of the restore window, or of a backoff.
    public required DateTimeOffset NextAttemptAt { get; init; }

    // While a run holds the job; a lease in the past tells a run that crashed.
    public DateTimeOffset? LeaseUntil { get; init; }

    // The deletion of an ancestor whose purge removed this target as well.
    public string? SupersededBy { get; init; }

    // What the purge has removed so far.
    public DeletionReport Report { get; init; } = new();

    // Only on a terminal job (Purged, Restored): the receipt's time to live.
    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public int? TimeToLiveInSeconds { get; init; }

    public bool IsTerminal => Status is DeletionStatus.Purged or DeletionStatus.Restored;

    public static string GetId(string deletionId) => $"{IdPrefix}{deletionId}";

    // The stamp of the target this job deletes.
    public DeletionNotice ToNotice() => new()
    {
        Kind = Kind,
        Organization = Organization,
        Project = Project,
        View = View,
        DeletionId = DeletionId,
        DeletedAt = DeletedAt,
        DeletedBy = DeletedBy,
        PurgeAfter = PurgeAfter,
    };

    // The job for its reader. Without details (a reader who may not delete or restore the target) only the fields of
    // the notice and the status: no projects, progress or report.
    public AccessPointDeletion ToAccessPointDeletion(bool canRestore, bool withDetails) => new()
    {
        DeletionId = DeletionId,
        Key = Key,
        Kind = Kind,
        DeletedAt = DeletedAt,
        DeletedBy = DeletedBy,
        PurgeAfter = PurgeAfter,
        Status = Status,
        Projects = withDetails ? Projects : null,
        PurgeRequestedAt = PurgeRequestedAt,
        PurgeRequestedBy = PurgeRequestedBy,
        RestoredAt = RestoredAt,
        RestoredBy = RestoredBy,
        StartedAt = StartedAt,
        CompletedAt = CompletedAt,
        Progress = withDetails ? ToProgress() : null,
        Report = withDetails ? Report : null,
        CanRestore = canRestore,
    };

    public ViewDeletion ToViewDeletion(bool canRestore, bool withDetails) => new()
    {
        DeletionId = DeletionId,
        Organization = Organization,
        Project = Project ?? string.Empty,
        View = View ?? string.Empty,
        WasRegistered = WasRegistered ?? false,
        DeletedAt = DeletedAt,
        DeletedBy = DeletedBy,
        PurgeAfter = PurgeAfter,
        Status = Status,
        PurgeRequestedAt = PurgeRequestedAt,
        PurgeRequestedBy = PurgeRequestedBy,
        RestoredAt = RestoredAt,
        RestoredBy = RestoredBy,
        StartedAt = StartedAt,
        CompletedAt = CompletedAt,
        Progress = withDetails ? ToProgress() : null,
        Report = withDetails ? Report : null,
        CanRestore = canRestore,
    };

    private DeletionProgress ToProgress() => new()
    {
        Stage = Stage,
        Attempts = Attempts,
        LastError = LastError,
        NextAttemptAt = IsTerminal ? null : NextAttemptAt,
    };
}
