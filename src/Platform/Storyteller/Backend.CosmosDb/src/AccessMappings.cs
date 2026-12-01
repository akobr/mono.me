using System.Collections.Generic;
using System.Linq;
using _42.Platform.Storyteller.Entities.Access;

namespace _42.Platform.Storyteller;

// An account is never rebuilt from its model: every writer copies the entity it read, so nothing can drop the record of
// its agreements.
internal static class AccessMappings
{
    public static Account ToAccount(this AccountEntity e) => new()
    {
        Id = e.Id,
        UserName = e.UserName,
        Name = e.Name,
        AccessMap = e.AccessMap,
        Agreements = e.Agreements.ToAgreements(),
    };

    // An entry that misses a member is left out: the account shows only complete acceptances.
    public static IReadOnlyList<AgreementAcceptance> ToAgreements(this IEnumerable<AgreementAcceptanceEntity?>? entries)
    {
        if (entries is null)
        {
            return [];
        }

        return entries
            .Where(entry => entry is { CustomerLicenseVersion: not null, DataProcessingVersion: not null, AcceptedAt: not null, Path: not null })
            .Select(entry => new AgreementAcceptance
            {
                CustomerLicenseVersion = entry!.CustomerLicenseVersion!,
                DataProcessingVersion = entry.DataProcessingVersion!,
                AcceptedAt = entry.AcceptedAt!.Value,
                Path = entry.Path!,
            })
            .ToArray();
    }

    public static AccessPoint ToAccessPoint(this AccessPointEntity e) => new()
    {
        Key = e.Key,
        AccessMap = e.AccessMap,
        MachineAuthentication = e.MachineAuthentication,
        Description = e.Description,
        Settings = e.ToProjectSettings(),
    };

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
