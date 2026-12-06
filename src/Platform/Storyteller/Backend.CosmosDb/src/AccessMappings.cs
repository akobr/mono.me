using System;
using System.Collections.Generic;
using _42.Platform.Storyteller.Entities.Access;

namespace _42.Platform.Storyteller;

internal static class AccessMappings
{
    public static Account ToAccount(this AccountEntity e) => new()
    {
        Id = e.Id,
        UserName = e.UserName,
        Name = e.Name,
        AccessMap = e.AccessMap,
    };

    public static AccountEntity ToEntity(this Account m) => new()
    {
        Id = m.Id,
        UserName = m.UserName,
        Name = m.Name,
        AccessMap = new(m.AccessMap),
    };

    public static AccessPoint ToAccessPoint(this AccessPointEntity e) => new()
    {
        Key = e.Key,
        AccessMap = e.AccessMap,
        MachineAuthentication = e.MachineAuthentication,
        Description = e.Description,
        Settings = e.ToProjectSettings(),
        Deletion = e.ToDeletionNotice(),
    };

    // The stamp of the point itself, null on an active point. A project of a deleted organization has none of its own:
    // its organization's point carries it.
    public static DeletionNotice? ToDeletionNotice(this AccessPointEntity e)
    {
        if (e.Deletion is not { } deletion)
        {
            return null;
        }

        var segments = e.Key.Split('.', 2);

        return new DeletionNotice
        {
            Kind = segments.Length == 2 ? DeletionTargetKind.Project : DeletionTargetKind.Organization,
            Organization = segments[0],
            Project = segments.Length == 2 ? segments[1] : null,
            DeletionId = deletion.DeletionId,
            DeletedAt = deletion.DeletedAt,
            DeletedBy = deletion.DeletedBy,
            PurgeAfter = deletion.PurgeAfter,
        };
    }

    // The tombstones of a project point's deleted views, by view name.
    public static IReadOnlyDictionary<string, DeletionNotice> ToViewDeletionNotices(this AccessPointEntity e)
    {
        var notices = new Dictionary<string, DeletionNotice>(StringComparer.Ordinal);

        if (e.DeletedViews is not { Count: > 0 } views)
        {
            return notices;
        }

        var segments = e.Key.Split('.', 2);

        if (segments.Length != 2)
        {
            return notices;
        }

        foreach (var (view, deletion) in views)
        {
            notices[view] = new DeletionNotice
            {
                Kind = DeletionTargetKind.View,
                Organization = segments[0],
                Project = segments[1],
                View = view,
                DeletionId = deletion.DeletionId,
                DeletedAt = deletion.DeletedAt,
                DeletedBy = deletion.DeletedBy,
                PurgeAfter = deletion.PurgeAfter,
            };
        }

        return notices;
    }

    // The settings of a project, the defaults (Version 0) when none were stored; null for an organization.
    public static ProjectSettings? ToProjectSettings(this AccessPointEntity e)
    {
        return e.Key.Contains('.')
            ? e.Settings?.ToModel() ?? new ProjectSettings()
            : null;
    }

    public static AccessPointEntity ToEntity(this AccessPoint m) => new()
    {
        Key = m.Key,
        AccessMap = new(m.AccessMap),
        MachineAuthentication = m.MachineAuthentication,
        Description = m.Description,
    };

    public static MachineAccess ToMachineAccess(this MachineAccessEntity e) => new()
    {
        Id = e.Id,
        ObjectId = e.ObjectId,
        AccessKey = e.AccessKey,
        Scopes = e.Scopes ?? [],
        AnnotationKey = e.AnnotationKey,
        CredentialKind = e.CredentialKind,
        CertificateThumbprint = e.CertificateThumbprint,
        LastRenewalAt = e.LastRenewalAt,
        CertificateLifetimeDays = e.CertificateLifetimeDays,
        CertificateNotAfter = e.NotAfter,
        UsesSharedCertificate = e.UsesSharedCertificate,
        FederationRules = e.FederationRules,
    };
}
