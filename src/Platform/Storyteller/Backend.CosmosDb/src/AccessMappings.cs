using System;
using System.Collections.Generic;
using System.Linq;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;

namespace _42.Platform.Storyteller;

// An account is never rebuilt from its model: every writer copies the entity it read, so nothing can drop the record of
// its agreements.
internal static class AccessMappings
{
    // The capacity of the account is the one of its latest acceptance: computed here, never stored.
    public static Account ToAccount(this AccountEntity e)
    {
        var agreements = e.Agreements.ToAgreements();

        return new Account
        {
            Id = e.Id,
            UserName = e.UserName,
            Name = e.Name,
            AccessMap = e.AccessMap,
            Agreements = agreements,
            SignedUpAs = agreements.Count > 0 ? agreements[^1].SignedUpAs : null,
        };
    }

    // An entry that misses a member is left out: the account shows only complete acceptances. An entry is complete with
    // the CLA version, the time and the path, and either a DPA version or the capacity Consumer. An entry without the
    // capacity was written before the question; it accepted the DPA, so it reads as Business.
    public static IReadOnlyList<AgreementAcceptance> ToAgreements(this IEnumerable<AgreementAcceptanceEntity?>? entries)
    {
        if (entries is null)
        {
            return [];
        }

        return entries
            .Where(IsComplete)
            .Select(entry => new AgreementAcceptance
            {
                CustomerLicenseVersion = entry!.CustomerLicenseVersion!,
                DataProcessingVersion = entry.DataProcessingVersion,
                AcceptedAt = entry.AcceptedAt!.Value,
                Path = entry.Path!,
                SignedUpAs = entry.SignedUpAs ?? AgreementSignUps.Business,
                AgeConfirmed = entry.AgeConfirmed,
            })
            .ToArray();

        static bool IsComplete(AgreementAcceptanceEntity? entry)
        {
            return entry is { CustomerLicenseVersion: not null, AcceptedAt: not null, Path: not null }
                && (entry.DataProcessingVersion is not null || entry.SignedUpAs == AgreementSignUps.Consumer);
        }
    }

    public static AccessPoint ToAccessPoint(this AccessPointEntity e) => new()
    {
        Key = e.Key,
        AccessMap = e.AccessMap,
        Type = e.IsOrganization() ? OrganizationTypeRules.Of(e.Type) : null,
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
        return e.IsOrganization()
            ? null
            : e.Settings?.ToModel() ?? new ProjectSettings();
    }

    public static bool IsOrganization(this AccessPointEntity e) => !e.Key.Contains('.');

    // The organization is the personal one of the account: the name an account keeps counts only while this holds.
    public static bool IsPersonalOf(this AccessPointEntity e, string accountId)
    {
        return e.Type == OrganizationTypes.Personal && string.Equals(e.PersonalAccountId, accountId, StringComparison.Ordinal);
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

    // The machine's own certificate. Null for a machine without one: its kind has none, it uses a shared certificate of
    // the project, or its creation has not finished.
    public static CertificateRecord? ToCertificateRecord(this MachineAccessEntity e)
    {
        if (string.IsNullOrEmpty(e.CertificateThumbprint) || !e.CredentialKind.IssuesCertificate() || e.UsesSharedCertificate)
        {
            return null;
        }

        return new CertificateRecord(
            e.Id,
            e.CertificateThumbprint,
            e.PreviousThumbprint,
            e.PreviousValidUntil,
            e.CertificateSerialNumber,
            e.NotBefore,
            e.NotAfter,
            e.IsRevoked,
            e.Scopes ?? [],
            e.AnnotationKey,
            e.LastRenewalAt,
            e.CredentialKind);
    }
}
