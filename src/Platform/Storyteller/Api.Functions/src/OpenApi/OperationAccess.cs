using System.Collections.Frozen;
using System.Reflection;

using _42.Platform.Storyteller.Api.Security;

using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;

namespace _42.Platform.Storyteller.Api.OpenApi;

// The callers an operation admits, for its security requirements in the document. An operation with the manual scheme is
// for users, and for machines when it is in Machines; one without any requirement is anonymous.
internal static class OperationAccess
{
    // The operations a machine may call: those of the functions marked [MachineAllowed], which the runtime reads too
    // (MachineAllowListMiddleware). An anonymous one is among them and still takes no credentials in the document, as it
    // has no manual scheme. An operation without the mark is documented for users only.
    public static readonly FrozenSet<string> Machines = ApiFunctions.All.Values
        .Where(FunctionCallers.AdmitsMachines)
        .Select(method => method.GetCustomAttribute<OpenApiOperationAttribute>()?.OperationId)
        .OfType<string>()
        .ToFrozenSet(StringComparer.Ordinal);

    // These answer 401 StepUpRequired with the RFC 9470 challenge when the user's sign-in is not recent (Auth:StepUp): role
    // and member changes, machine credentials, write consents for client apps, the reads and writes of secret values, and the
    // delete, restore and purge of an organization, a project or a view. Restore and purge of key/values report it per item instead (200).
    public static readonly FrozenSet<string> StepUp = FrozenSet.ToFrozenSet(
    [
        Definitions.RouteIds.Access.GrantUserAccess,
        Definitions.RouteIds.Access.RevokeUserAccess,
        Definitions.RouteIds.Access.SetMemberRole,
        Definitions.RouteIds.Access.RemoveMember,
        Definitions.RouteIds.Access.CreateInvitation,
        Definitions.RouteIds.Access.ApproveWriteConsent,
        Definitions.RouteIds.Access.CreateMachineAccess,
        Definitions.RouteIds.Access.ResetMachineAccess,
        Definitions.RouteIds.Access.IssueSharedCertificate,
        Definitions.RouteIds.Access.SetFederatedIssuer,
        Definitions.RouteIds.Access.SetMachineFederationRules,
        Definitions.RouteIds.Access.DeleteAccessPoint,
        Definitions.RouteIds.Access.RestoreAccessPoint,
        Definitions.RouteIds.Access.PurgeAccessPoint,
        Definitions.RouteIds.Views.DeleteView,
        Definitions.RouteIds.Views.RestoreView,
        Definitions.RouteIds.Views.PurgeView,
        Definitions.RouteIds.KeyValues.GetKeyValue,
        Definitions.RouteIds.KeyValues.SetKeyValue,
        Definitions.RouteIds.KeyValues.DeleteKeyValue,
        Definitions.RouteIds.KeyValues.ProtectKeyValues,
        Definitions.RouteIds.KeyValues.GetKeyValueVersion,
        Definitions.RouteIds.KeyValues.GetKeyValueVersionDiff,
        Definitions.RouteIds.KeyValues.GetKeyValueVersionDiffCustom,
        Definitions.RouteIds.KeyValues.ExportKeyValues,
        Definitions.RouteIds.KeyValues.ImportKeyValues,
        Definitions.RouteIds.KeyValues.AddRecipient,
        Definitions.RouteIds.KeyValues.UpdateRecipient,
    ],
    StringComparer.Ordinal);

    // A machine renews its certificate with the certificate itself, and with its API key when its kind needs both.
    public static readonly FrozenSet<string> CertificateRenewal = FrozenSet.ToFrozenSet([Definitions.RouteIds.Access.RenewMachineCertificate], StringComparer.Ordinal);
}
