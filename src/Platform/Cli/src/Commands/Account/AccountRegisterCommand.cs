using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using _42.CLI.Toolkit;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Sharprompt;

namespace _42.Platform.Cli.Commands.Account;

[Command(CommandNames.REGISTER, Description = "Register new account with 2S platform.")]
public class AccountRegisterCommand : BaseCommand
{
    // The create named no versions of the agreements, or ones that are no longer current.
    private const string AgreementVersionsOutdated = "AgreementVersionsOutdated";

    private static readonly Regex InvalidCharacterRegex = new(@"[^a-z0-9\-_]", RegexOptions.Compiled);

    private readonly IAccessApiClient _accessApi;
    private readonly IAuthenticationService _authentication;
    private readonly IUserSettingsStore _settings;

    public AccountRegisterCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        IAuthenticationService authentication,
        IUserSettingsStore settings)
        : base(console)
    {
        _accessApi = accessApi;
        _authentication = authentication;
        _settings = settings;
    }

    public override async Task<int> OnExecuteAsync()
    {
        try
        {
            var account = await _accessApi.GetAccountAsync();
            Console.WriteImportant(
                $"You are already registered as {account.UserName} ",
                $"#{account.Id}".ThemedLowlight(Console.Theme));
            return ExitCodes.SUCCESS;
        }
        catch (ApiException e) when (e.StatusCode is not (int)HttpStatusCode.NotFound)
        {
            throw;
        }
        catch (ApiException)
        {
            // not registered - continue
        }

        var user = await _authentication.GetSignedInUserAsync();

        if (user is null)
        {
            Console.WriteImportant(
                "You are not logged in, please call ",
                "sform login".ThemedHighlight(Console.Theme),
                " first.");

            return ExitCodes.WARNING_INTERACTION_NEEDED;
        }

        var identifier = user.UserName;

        // A registered or a signed-out user is told so above, also without a terminal.
        Console.EnsureInteractive(
            "the organization and the project of the new account",
            "Run sform account register in a terminal.");

        // Creating the account accepts the agreements, so the person reads them before answering.
        var agreements = await GetAgreementsAsync();

        if (agreements is not null)
        {
            Console.WriteLine(["By creating the account, you accept ", .. Describe(agreements), "."]);
        }

        var organizationName = Console.Input(new InputOptions<string>
        {
            Message = "Name of your organization",
            DefaultValue = GetPossibleOrganizationName(identifier),
        });

        var projectName = Console.Input(new InputOptions<string>
        {
            Message = "Name of your project",
            DefaultValue = "main",
        });

        var projectKey = $"{organizationName}.{projectName}";
        _42.Platform.Storyteller.Sdk.Account newAccount;

        try
        {
            newAccount = await _accessApi.CreateAccountAsync(new AccountCreate
            {
                Organization = organizationName,
                Project = projectName,
                CustomerLicenseVersion = agreements?.CustomerLicense.Version,
                DataProcessingVersion = agreements?.DataProcessing.Version,
            });
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.Conflict && e.GetErrorCode() == AgreementVersionsOutdated)
        {
            return await ReportChangedAgreementsAsync();
        }

        Console.WriteImportant($"Account {newAccount.UserName} ({newAccount.Name}) has been created.");
        Console.WriteLine(
            "Default project set to ",
            projectKey.ThemedHighlight(Console.Theme),
            " with ",
            Platform.Storyteller.Constants.DefaultViewName.ThemedHighlight(Console.Theme),
            " view.");

        AccountSetCommand.SaveDefaultProject(Console, _settings, organizationName, projectName);
        return ExitCodes.SUCCESS;
    }

    // The current agreements of the deployment, or null when it asks for none (404).
    private async Task<CurrentAgreements?> GetAgreementsAsync()
    {
        try
        {
            return await _accessApi.GetAgreementsAsync();
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // Nothing was created: the person reads the new versions and runs the command again.
    private async Task<int> ReportChangedAgreementsAsync()
    {
        Console.WriteImportant("The agreements changed while you were registering, so no account was created.");
        var agreements = await GetAgreementsAsync();

        // The deployment may have stopped asking for them meanwhile: then there is nothing to review.
        if (agreements is null)
        {
            Console.WriteLine("Run the command again.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        Console.WriteLine(["The current ones are ", .. Describe(agreements), "."]);
        Console.WriteLine("Review them, then run the command again.");
        return ExitCodes.ERROR_WRONG_INPUT;
    }

    private object[] Describe(CurrentAgreements agreements)
    {
        return
        [
            "the Customer License Agreement ",
            agreements.CustomerLicense.Version.ThemedHighlight(Console.Theme),
            $" ({agreements.CustomerLicense.Url}) and the Data Processing Agreement ",
            agreements.DataProcessing.Version.ThemedHighlight(Console.Theme),
            $" ({agreements.DataProcessing.Url})",
        ];
    }

    private static string GetPossibleOrganizationName(string text)
    {
        var lowerKey = text.Trim().ToLowerInvariant();
        var normalizedKey = InvalidCharacterRegex.Replace(lowerKey, "_");
        return normalizedKey;
    }
}
