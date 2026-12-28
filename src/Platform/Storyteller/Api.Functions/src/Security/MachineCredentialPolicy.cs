using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Security;

// A bearer token is checked against the policy of the project the request resolves (the access check): an
// identity provider machine token only where ClientCredentials is enabled, a Storyteller token only where Federated
// is. API key and certificate machines are checked by MachineAuthenticationMiddleware.
public static class MachineCredentialPolicy
{
    public static async Task EnsureAllowedAsync(FunctionContext context, string organization, string project)
    {
        if (!context.Items.TryGetValue(FunctionContextItemKeys.MachineCredentialKind, out var value)
            || value is not MachineCredentialKind kind)
        {
            return;
        }

        var policyStore = context.InstanceServices.GetService<IMachineAuthenticationPolicyStore>();
        var availability = context.InstanceServices.GetService<IDeploymentAvailability>() ?? new AppSettingsAvailability();
        var offered = await availability.GetForAsync(kind, context.CancellationToken);
        var stored = policyStore is null ? null : await policyStore.GetAsync(organization, project);
        var policy = MachineAuthenticationPolicies.Resolve(stored, offered.MachineAuthentication);

        if (!policy.IsEnabled(kind))
        {
            var enabled = policy.EnabledCredentialKinds is { Count: > 0 } kinds ? string.Join(", ", kinds) : "none";
            throw new SecurityTokenException(
                $"The project {organization}.{project} does not enable {Describe(kind)} for machines ({enabled}).");
        }
    }

    // The last question, for a machine that is right in everything else: whether the plan of its organization still has its
    // kind, or had it until recently (403 FeatureNotInPlan). Asked after the deleted-target gate, so a machine of a deleted
    // organization or project stays a plain 401.
    public static async Task EnsureInPlanAsync(FunctionContext context, string organization)
    {
        if (context.Items.TryGetValue(FunctionContextItemKeys.MachineCredentialKind, out var value)
            && value is MachineCredentialKind kind
            && context.InstanceServices.GetService<IOrganizationPlans>() is { } plans)
        {
            await plans.EnsureMachineWorksAsync(organization, kind, context.CancellationToken);
        }
    }

    private static string Describe(MachineCredentialKind kind)
    {
        return kind switch
        {
            MachineCredentialKind.ClientCredentials => "client credentials",
            MachineCredentialKind.Federated => "workload identity federation",
            _ => kind.ToString("G"),
        };
    }
}
