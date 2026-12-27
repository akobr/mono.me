using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Options;
using Sharprompt;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.GET, Description = "Get an access point with its users (for administrators).", ExtendedHelpText = HelpDetail)]
public class AccessPointGetCommand : BaseCommand
{
    // After the options of 'sform account points get --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        Shows the members with their roles, then the organization: its type, its plan,
        and the features, machine kinds and secret levels that are not available or
        come from an add-on. For a project, these are the ones of its organization.

        A user needs the Administrator role on the access point. A machine cannot read
        it, whatever its scopes.
        """;

    private readonly IAccessApiClient _accessApi;
    private readonly AccessDefaultOptions _accessDefault;

    public AccessPointGetCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        IOptions<AccessDefaultOptions> accessDefaultOptions)
        : base(console)
    {
        _accessApi = accessApi;
        _accessDefault = accessDefaultOptions.Value;
    }

    [Option("-p|--pointKey", CommandOptionType.SingleValue, Description = "An access point key to get.")]
    public string? PointKey { get; set; }

    public override async Task<int> OnExecuteAsync()
    {
        // The list to choose from needs a terminal: without one, fail before any call.
        if (PointKey is null)
        {
            Console.EnsureInteractiveValue("the access point", "Pass it with -p|--pointKey <organizationName>[.<projectName>].");
        }

        _42.Platform.Storyteller.Sdk.Account account;

        try
        {
            account = await _accessApi.GetAccountAsync();
        }
        catch (ApiException e) when (e.StatusCode is (int)HttpStatusCode.NotFound)
        {
            Console.Write(
                "You account is not registered, to create a registration call ",
                "sform account register ".ThemedHighlight(Console.Theme),
                "command.");
            return ExitCodes.WARNING_INTERACTION_NEEDED;
        }

        var pointKey = PointKey ?? SelectPossiblePoint(account);

        if (!account.AccessMap.TryGetValue(pointKey, out var role))
        {
            Console.WriteLine($"No access point with key '{pointKey}' has been found.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (role < AccountRole.Administrator)
        {
            Console.WriteLine($"You don't have administration permissions to the access point '{pointKey}'.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var point = await _accessApi.GetAccessPointAsync(pointKey);
        var accesses = point.AccessMap.OrderBy(a => a.Key);

        Console.WriteLine();
        Console.WriteHeader("Access point ", pointKey.ThemedHighlight(Console.Theme));

        foreach (var access in accesses)
        {
            Console.WriteLine($" - {access.Key} ", $"[{access.Value:G}]".ThemedLowlight(Console.Theme));
        }

        // A project has no type and no plan of its own.
        var features = await _accessApi.TryGetFeaturesAsync(pointKey);
        Console.WriteOrganization(pointKey.Split('.')[0], point.Type, features, DateTimeOffset.UtcNow);
        return ExitCodes.SUCCESS;
    }

    private string SelectPossiblePoint(_42.Platform.Storyteller.Sdk.Account account)
    {
        var selectOptions = new SelectOptions<string>
        {
            Message = "Which access point would you like to get",
            Items = account.AccessMap
                .Where(access => access.Value >= AccountRole.Administrator)
                .Select(access => access.Key)
                .OrderBy(access => access),
        };

        if (!string.IsNullOrWhiteSpace(_accessDefault.ProjectName))
        {
            selectOptions.DefaultValue = $"{_accessDefault.OrganizationName}.{_accessDefault.ProjectName}";
        }

        var projectKey = Console.Select(selectOptions);
        return projectKey;
    }
}

