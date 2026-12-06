using System.Net;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.Configuration;

[Command(CommandNames.DELETE, CommandNames.REMOVE, Description = "Delete a configuration.")]
public class ConfigDeleteCommand : BaseContextCommand
{
    private readonly IConfigurationsApiClient _configurationApi;

    public ConfigDeleteCommand(
        IExtendedConsole console,
        IConfigurationsApiClient configurationApi,
        ICommandContext context)
        : base(console, context)
    {
        _configurationApi = configurationApi;
    }

    [Argument(0, Description = "An annotation key to delete the configuration for.")]
    public string AnnotationKey { get; set; } = string.Empty;

    protected override async Task<int> ExecuteAsync()
    {
        try
        {
            await _configurationApi.DeleteConfigurationAsync(
                Context.OrganizationName,
                Context.ProjectName,
                Context.ViewName,
                AnnotationKey);
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound && !e.IsDeletedTarget())
        {
            Console.WriteLine($"The configuration for '{AnnotationKey}' has not been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        Console.WriteImportant($"The configuration for '{AnnotationKey}' has been deleted.");
        return ExitCodes.SUCCESS;

    }
}

