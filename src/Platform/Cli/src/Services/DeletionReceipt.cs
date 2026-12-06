using System;
using System.Collections.Generic;
using _42.Platform.Storyteller.Sdk;
using DeletionStatus = _42.Platform.Storyteller.DeletionStatus;

namespace _42.Platform.Cli.Services;

/// <summary>
/// A deletion of an organization, a project or a view as sform prints it and waits for its purge: the deletion of an
/// access point and of a view of the API in one shape.
/// </summary>
public sealed record DeletionReceipt
{
    public required string DeletionId { get; init; }

    // "the project 'acme.web'", "the organization 'acme'", "the view 'preview' of 'acme.web'"
    public required string Subject { get; init; }

    // The command that restores it, e.g. "sform account points restore acme.web".
    public required string RestoreCommand { get; init; }

    public required DeletionStatus Status { get; init; }

    public DateTimeOffset DeletedAt { get; init; }

    public AuditActor? DeletedBy { get; init; }

    public DateTimeOffset PurgeAfter { get; init; }

    public DateTimeOffset? PurgeRequestedAt { get; init; }

    public DeletionProgress? Progress { get; init; }

    public DeletionReport? Report { get; init; }

    public bool CanRestore { get; init; }

    // An organization: every project it removes.
    public IReadOnlyList<string> Projects { get; init; } = [];

    public static DeletionReceipt Of(AccessPointDeletion deletion)
    {
        ArgumentNullException.ThrowIfNull(deletion);

        return new DeletionReceipt
        {
            DeletionId = deletion.DeletionId,
            Subject = SubjectOf(deletion.Kind, deletion.Key),
            RestoreCommand = $"sform account points restore {deletion.Key}",
            Status = StatusOf(deletion.Status.ToString()),
            DeletedAt = deletion.DeletedAt,
            DeletedBy = deletion.DeletedBy,
            PurgeAfter = deletion.PurgeAfter,
            PurgeRequestedAt = deletion.PurgeRequestedAt,
            Progress = deletion.Progress,
            Report = deletion.Report,
            CanRestore = deletion.CanRestore,
            Projects = deletion.Projects is { } projects ? [.. projects] : [],
        };
    }

    public static DeletionReceipt Of(ViewDeletion deletion)
    {
        ArgumentNullException.ThrowIfNull(deletion);

        var project = $"{deletion.Organization}.{deletion.Project}";

        return new DeletionReceipt
        {
            DeletionId = deletion.DeletionId,
            Subject = $"the view '{deletion.View}' of '{project}'",
            RestoreCommand = $"sform story views restore {deletion.View} -p {project}",
            Status = StatusOf(deletion.Status.ToString()),
            DeletedAt = deletion.DeletedAt,
            DeletedBy = deletion.DeletedBy,
            PurgeAfter = deletion.PurgeAfter,
            PurgeRequestedAt = deletion.PurgeRequestedAt,
            Progress = deletion.Progress,
            Report = deletion.Report,
            CanRestore = deletion.CanRestore,
        };
    }

    // "the organization 'acme'" or "the project 'acme.web'".
    public static string SubjectOf(AccessPointDeletionKind kind, string key)
    {
        return kind == AccessPointDeletionKind.Organization
            ? $"the organization '{key}'"
            : $"the project '{key}'";
    }

    // The two models of the API share the statuses of the backend by name.
    private static DeletionStatus StatusOf(string status)
    {
        return Enum.TryParse<DeletionStatus>(status, ignoreCase: false, out var parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(status), status, "An unknown status of a deletion.");
    }
}
