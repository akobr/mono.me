using _42.Platform.Storyteller.Accessing;

using Microsoft.Azure.Functions.Worker;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Security;

// A machine acts only in the project its credentials were issued for (424-241). API keys and certificates name it
// (MachineAuthenticationMiddleware), and so do the Storyteller tokens of federated machines (BearerAuthenticationMiddleware):
// the organization and project of the route must be exactly those, compared ordinally before anything of the route's
// project is read (checking the credentials read their own records and the policy of their own project). An identity
// provider's client-credentials token names no project; such a machine is found by its id in the route's project only.
// Every other machine identity without them is refused, and the bearer middleware takes no machine without its kind: a new
// way of authenticating machines cannot forget them.
internal static class MachineCredentialScope
{
    // Throws SecurityTokenException (401, the answer of a machine that does not exist in the route's project).
    public static void EnsureIssuedFor(FunctionContext context, string machineId, string organization, string project)
    {
        if (IsIssuedFor(context, organization, project))
        {
            return;
        }

        throw TryGet(context, out var issuedOrganization, out var issuedProject)
            ? new SecurityTokenException($"The credentials of the machine {machineId} were issued for the project {issuedOrganization}.{issuedProject}, not {organization}.{project}.")
            : new SecurityTokenException($"The credentials of the machine {machineId} name no project.");
    }

    public static bool IsIssuedFor(FunctionContext context, string organization, string project)
    {
        if (IsClientCredentials(context))
        {
            return true;
        }

        return TryGet(context, out var issuedOrganization, out var issuedProject)
            && string.Equals(issuedOrganization, organization, StringComparison.Ordinal)
            && string.Equals(issuedProject, project, StringComparison.Ordinal);
    }

    private static bool IsClientCredentials(FunctionContext context)
    {
        return context.Items.TryGetValue(FunctionContextItemKeys.MachineCredentialKind, out var value)
            && value is MachineCredentialKind.ClientCredentials;
    }

    private static bool TryGet(FunctionContext context, out string organization, out string project)
    {
        organization = context.Items.TryGetValue(FunctionContextItemKeys.MachineOrganization, out var organizationValue)
            ? organizationValue as string ?? string.Empty
            : string.Empty;
        project = context.Items.TryGetValue(FunctionContextItemKeys.MachineProject, out var projectValue)
            ? projectValue as string ?? string.Empty
            : string.Empty;
        return organization.Length > 0 && project.Length > 0;
    }
}
