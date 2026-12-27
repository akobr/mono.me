using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// What a deletion removes: an organization (with all its projects), a project, or a view of a project.
[JsonConverter(typeof(StringEnumConverter))]
public enum DeletionTargetKind
{
    Organization = 0,
    Project,
    View,
}

// Pending: restorable until PurgeAfter. Purging: the purge has started (no restore). Purged: everything is removed.
// Restored: undone. Failed: the last attempt failed; the job resumes from its checkpoint at NextAttemptAt.
[JsonConverter(typeof(StringEnumConverter))]
public enum DeletionStatus
{
    Pending = 0,
    Purging,
    Purged,
    Restored,
    Failed,
}

// The stages of a purge, in their order: access first, the access point last. A job stores its stage by name and
// resumes there.
[JsonConverter(typeof(StringEnumConverter))]
public enum DeletionStage
{
    Machines = 0,
    Credentials,
    Data,
    Keys,
    Archives,
    Invitations,
    Accounts,
    Sweep,
    Finalize,
    Done,
}

// The stamp on a deleted target (AccessPoint.Deletion, View.Deletion) and the Details of a 404 …Deleted.
public record class DeletionNotice
{
    public required DeletionTargetKind Kind { get; init; }

    public required string Organization { get; init; }

    // The project of a deleted project or view; null for an organization.
    public string? Project { get; init; }

    // The view of a deleted view; null otherwise.
    public string? View { get; init; }

    // Guid v7 ("N").
    public required string DeletionId { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    // When the restore window closes and the purge may start.
    public required DateTimeOffset PurgeAfter { get; init; }
}

// Where a purge is and why it waits.
public record class DeletionProgress
{
    public required DeletionStage Stage { get; init; }

    // Failed attempts in a row; a run that saves progress resets it.
    public int Attempts { get; init; }

    // No secrets, at most 500 characters.
    public string? LastError { get; init; }

    public DateTimeOffset? NextAttemptAt { get; init; }
}

// What a purge removed (real counts, not the preview's).
public record class DeletionReport
{
    public int Projects { get; init; }

    public int Machines { get; init; }

    // Shared certificates (scr.*), federated issuers and the retired certificate records of older deployments (mcert.*).
    public int Credentials { get; init; }

    // The removed items per partition kind: rst, sbt, template, schema, meta, kv, audit, usage, transfer, access,
    // federation, other.
    public IReadOnlyDictionary<string, int> Items { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);

    public int Keys { get; init; }

    public int Archives { get; init; }

    public int Invitations { get; init; }

    public int Accounts { get; init; }

    public double RequestCharge { get; init; }

    // What an operator has to do after the purge, e.g. remove the binding of a dedicated Managed HSM that keeps the
    // organization's name reserved; null when nothing.
    public IReadOnlyList<string>? Notes { get; init; }
}

// The deletion of an organization or a project.
public record class AccessPointDeletion
{
    public required string DeletionId { get; init; }

    // The access point: the organization, or organization.project.
    public required string Key { get; init; }

    // Organization or Project.
    public required DeletionTargetKind Kind { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    public required DeletionStatus Status { get; init; }

    // An organization: every project key it removes.
    public IReadOnlyList<string>? Projects { get; init; }

    public DateTimeOffset? PurgeRequestedAt { get; init; }

    public AuditActor? PurgeRequestedBy { get; init; }

    public DateTimeOffset? RestoredAt { get; init; }

    public AuditActor? RestoredBy { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public DeletionProgress? Progress { get; init; }

    public DeletionReport? Report { get; init; }

    // For the caller: Pending, before PurgeAfter, and the caller may restore.
    public bool CanRestore { get; init; }
}

// The deletion of a view.
public record class ViewDeletion
{
    public required string DeletionId { get; init; }

    public required string Organization { get; init; }

    public required string Project { get; init; }

    public required string View { get; init; }

    // The view had a registration when it was deleted; a restore registers it again only then.
    public bool WasRegistered { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }

    public required AuditActor DeletedBy { get; init; }

    public required DateTimeOffset PurgeAfter { get; init; }

    public required DeletionStatus Status { get; init; }

    public DateTimeOffset? PurgeRequestedAt { get; init; }

    public AuditActor? PurgeRequestedBy { get; init; }

    public DateTimeOffset? RestoredAt { get; init; }

    public AuditActor? RestoredBy { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public DeletionProgress? Progress { get; init; }

    public DeletionReport? Report { get; init; }

    // For the caller: Pending, before PurgeAfter, and the caller may restore.
    public bool CanRestore { get; init; }
}

// What a deletion would remove, counted before the delete.
public record class DeletionPreview
{
    public required DeletionTargetKind Kind { get; init; }

    // organization, organization.project or organization.project.view.
    public required string Key { get; init; }

    // An organization: all its projects, members or not.
    public IReadOnlyList<string> Projects { get; init; } = [];

    public int Views { get; init; }

    public int Annotations { get; init; }

    public int Configurations { get; init; }

    // Public pairs.
    public int KeyValues { get; init; }

    // Standard, Hsm, Byok and Hyok pairs.
    public int Secrets { get; init; }

    public int Machines { get; init; }

    public int Members { get; init; }

    // Pending invitations.
    public int Invitations { get; init; }

    // When the counts were taken; they are cached for up to 3 minutes.
    public required DateTimeOffset CountedAt { get; init; }
}

// The open deletions of the organizations and projects the caller may restore or purge, newest first.
public record class DeletionList
{
    public required IReadOnlyList<AccessPointDeletion> Items { get; init; }
}
