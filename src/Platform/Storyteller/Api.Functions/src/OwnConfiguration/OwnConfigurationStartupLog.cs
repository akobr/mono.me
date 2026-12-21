using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.OwnConfiguration;

// Logs at the start what the API's own configuration takes and as whom: the configuration's source is added before the
// container exists, so it has no logger of its own then. Never a value of a variable but the key, which is no secret.
internal sealed class OwnConfigurationStartupLog : IHostedService
{
    private readonly OwnConfigurationPlan _plan;
    private readonly ILogger<OwnConfigurationStartupLog> _logger;

    public OwnConfigurationStartupLog(OwnConfigurationPlan plan, ILogger<OwnConfigurationStartupLog> logger)
    {
        _plan = plan;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "The API reads its own configuration {Key}, the sections {Sections}, as {Credential}.",
            _plan.Key,
            string.Join(", ", _plan.Sections),
            _plan.Credential?.ToString() ?? "the actor System");

        if (_plan.ExhibitionLeftOut)
        {
            _logger.LogInformation(
                "The section Exhibition is not read from the platform: outside Development both {OrganizationPin} and {OwnerPin} must be set as app settings.",
                OwnConfigurationEntryPoint.ExhibitionPins[0],
                OwnConfigurationEntryPoint.ExhibitionPins[1]);
        }

        if (_plan.IsNotFederatedOutsideDevelopment)
        {
            _logger.LogWarning(
                "The API reads its own configuration with the credential kind {Credential}, not Federated, outside Development: a deployment is meant to read as its Federated machine on its managed identity, without a long-lived secret (STORYTELLER_CLIENT_ID and STORYTELLER_MANAGED_IDENTITY_RESOURCE).",
                _plan.Credential);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
