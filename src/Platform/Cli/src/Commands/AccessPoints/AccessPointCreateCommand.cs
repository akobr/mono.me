using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Commands.Account;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Sharprompt;

namespace _42.Platform.Cli.Commands.AccessPoints;

[Command(CommandNames.CREATE, Description = "Create a new project (access point).", ExtendedHelpText = HelpDetail)]
public class AccessPointCreateCommand : BaseCommand
{
    // After the options of 'sform account points create --help', as it is: the empty first line separates it from
    // them, and no line is longer than 79 characters. No note: a new organization needs no role.
    internal const string HelpDetail = """

        The command asks whether a new organization is personal or commercial. A
        private person gets a personal one, and an account has at most one personal
        organization.

        A new organization is created with the project, and you become the Owner of
        both. A project in an existing organization needs the Owner role on the
        organization. A machine cannot create a project, whatever its scopes.
        """;

    // The answers to the question for the type of a new organization, in the words of "How do you sign up?".
    private const string PersonalChoice = "Personal (for myself, outside any business)";
    private const string CommercialChoice = "Commercial (for a company, a sole trader, or my employer)";

    private readonly IAccessApiClient _accessApi;
    private readonly IUserSettingsStore _settings;

    public AccessPointCreateCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        IUserSettingsStore settings)
        : base(console)
    {
        _accessApi = accessApi;
        _settings = settings;
    }

    public override async Task<int> OnExecuteAsync()
    {
        // The organization and the project are asked for; there are no options for them yet.
        Console.EnsureInteractive(
            "the organization and the name of the new project",
            "Run sform account points create in a terminal.");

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

        var (organizationName, organizationType) = SelectOrInputOrganization(account);

        var projectName = Console.Input(new InputOptions<string>
        {
            Message = "Name of your new project",
        });

        await _accessApi.CreateAccessPointAsync(new AccessPointCreate
        {
            Organization = organizationName,
            Project = projectName,
            OrganizationType = organizationType,
        });

        AccountSetCommand.SaveDefaultProject(Console, _settings, organizationName, projectName);
        return ExitCodes.SUCCESS;
    }

    // The type only of a new organization: a project changes nothing about the one it is added to.
    private (string Name, string? Type) SelectOrInputOrganization(_42.Platform.Storyteller.Sdk.Account account)
    {
        const string createNew = "Create new";
        var existingOrganizations = account.AccessMap
            .Where(access => !access.Key.Contains('.'))
            .Select(access => access.Key)
            .OrderBy(access => access);

        var organizationName = Console.Select(new SelectOptions<string>
        {
            Message = "Select existing organization or create new",
            Items = new[] { createNew }.Concat(existingOrganizations),
            DefaultValue = createNew,
        });

        if (organizationName != createNew)
        {
            return (organizationName, null);
        }

        organizationName = Console.Input(new InputOptions<string>
        {
            Message = "Name of your organization",
        });

        return (organizationName, GetOrganizationType(account));
    }

    // Personal or Commercial (OrganizationTypes). The API refuses a commercial one to a private person, so they aren't
    // asked; an account that accepted no agreements acts for a business.
    private string GetOrganizationType(_42.Platform.Storyteller.Sdk.Account account)
    {
        if (account.SignedUpAs == Platform.Storyteller.AgreementSignUps.Consumer)
        {
            Console.WriteLine("The organization will be personal, because you signed up as a private person. For a commercial one, first switch to business on the account page of the admin UI.");
            return Platform.Storyteller.OrganizationTypes.Personal;
        }

        return Console.Select(new SelectOptions<string>
        {
            Message = "Is your organization personal or commercial?",
            Items = [Platform.Storyteller.OrganizationTypes.Commercial, Platform.Storyteller.OrganizationTypes.Personal],
            TextSelector = type => type == Platform.Storyteller.OrganizationTypes.Personal ? PersonalChoice : CommercialChoice,
        });
    }
}

