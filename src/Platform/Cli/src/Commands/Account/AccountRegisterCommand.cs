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
using Microsoft.Extensions.Options;
using Sharprompt;

namespace _42.Platform.Cli.Commands.Account;

[Command(CommandNames.REGISTER, Description = "Register new account with 2S platform.")]
public class AccountRegisterCommand : BaseCommand
{
    // The create named no versions of the agreements, or ones that are no longer current.
    private const string AgreementVersionsOutdated = "AgreementVersionsOutdated";

    // The answers to "How do you sign up?" (CLA 1 and 2): sole traders and people who act for their employer are businesses.
    private const string BusinessChoice = "As a business (a company, a sole trader, or for my employer)";
    private const string ConsumerChoice = "As a private person (for myself, outside any business)";

    private static readonly Regex InvalidCharacterRegex = new(@"[^a-z0-9\-_]", RegexOptions.Compiled);

    private readonly IAccessApiClient _accessApi;
    private readonly IAuthenticationService _authentication;
    private readonly IUserSettingsStore _settings;
    private readonly GeneralOptions _general;

    public AccountRegisterCommand(
        IExtendedConsole console,
        IAccessApiClient accessApi,
        IAuthenticationService authentication,
        IUserSettingsStore settings,
        IOptions<GeneralOptions> generalOptions)
        : base(console)
    {
        _accessApi = accessApi;
        _authentication = authentication;
        _settings = settings;
        _general = generalOptions.Value;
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

        // Creating the account accepts the agreements: the person says how they sign up, which decides the agreements they
        // accept, confirms the age, and reads them before naming the organization and the project.
        var agreements = await GetAgreementsAsync();
        string? signedUpAs = null;

        if (agreements is not null)
        {
            signedUpAs = AskHowToSignUp();

            if (!Console.Confirm(new ConfirmOptions { Message = "Are you at least 18 years old?" }))
            {
                Console.WriteImportant("You must be at least 18 to sign up.");
                return ExitCodes.WARNING_ABORTED;
            }

            Console.WriteLine(["By creating the account, you accept ", .. Describe(agreements, signedUpAs), "."]);

            // A private person accepts no Data Processing Agreement; the Privacy Policy covers their personal data.
            if (!IsBusiness(signedUpAs) && !string.IsNullOrEmpty(agreements.PrivacyPolicyUrl))
            {
                Console.WriteLine($"The Privacy Policy says how we handle your personal data ({agreements.PrivacyPolicyUrl}).");
            }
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
            // Without agreements, neither the answer nor the age is asked or sent. A private person sends no DPA version.
            newAccount = await _accessApi.CreateAccountAsync(new AccountCreate
            {
                Organization = organizationName,
                Project = projectName,
                CustomerLicenseVersion = agreements?.CustomerLicense.Version,
                DataProcessingVersion = IsBusiness(signedUpAs) ? agreements?.DataProcessing.Version : null,
                SignedUpAs = signedUpAs,
                AgeConfirmed = agreements is null ? null : true,
            });
        }
        catch (ApiException e) when (e.StatusCode == (int)HttpStatusCode.Conflict && e.GetErrorCode() == AgreementVersionsOutdated)
        {
            return await ReportChangedAgreementsAsync(signedUpAs);
        }

        Console.WriteImportant($"Account {newAccount.UserName} ({newAccount.Name}) has been created.");
        Console.WriteLine(
            "Default project set to ",
            projectKey.ThemedHighlight(Console.Theme),
            " with ",
            Platform.Storyteller.Constants.DefaultViewName.ThemedHighlight(Console.Theme),
            " view.");

        AccountSetCommand.SaveDefaultProject(Console, _settings, organizationName, projectName);
        Console.WriteNextSteps(HostedPlatform.IsHostedApi(_general.BaseUrl));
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

    // Business or Consumer (AgreementSignUps); the items are the values the API takes, shown as the person's answers.
    private string AskHowToSignUp()
    {
        return Console.Select(new SelectOptions<string>
        {
            Message = "How do you sign up?",
            Items = [Platform.Storyteller.AgreementSignUps.Business, Platform.Storyteller.AgreementSignUps.Consumer],
            TextSelector = signedUpAs => IsBusiness(signedUpAs) ? BusinessChoice : ConsumerChoice,
        });
    }

    // Nothing was created: the person reads the new versions of what their answer accepts and runs the command again.
    private async Task<int> ReportChangedAgreementsAsync(string? signedUpAs)
    {
        Console.WriteImportant("The agreements changed while you were registering, so no account was created.");
        var agreements = await GetAgreementsAsync();

        // The deployment may have stopped asking for them meanwhile: then there is nothing to review.
        if (agreements is null)
        {
            Console.WriteLine("Run the command again.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (IsBusiness(signedUpAs))
        {
            Console.WriteLine(["The current ones are ", .. Describe(agreements, signedUpAs), "."]);
            Console.WriteLine("Review them, then run the command again.");
        }
        else
        {
            Console.WriteLine(["The current one is ", .. Describe(agreements, signedUpAs), "."]);
            Console.WriteLine("Review it, then run the command again.");
        }

        return ExitCodes.ERROR_WRONG_INPUT;
    }

    // The agreements the answer accepts: both for a business, the Customer License Agreement alone for a private person.
    private object[] Describe(CurrentAgreements agreements, string? signedUpAs)
    {
        object[] customerLicense =
        [
            "the Customer License Agreement ",
            agreements.CustomerLicense.Version.ThemedHighlight(Console.Theme),
            $" ({agreements.CustomerLicense.Url})",
        ];

        if (!IsBusiness(signedUpAs))
        {
            return customerLicense;
        }

        return
        [
            .. customerLicense,
            " and the Data Processing Agreement ",
            agreements.DataProcessing.Version.ThemedHighlight(Console.Theme),
            $" ({agreements.DataProcessing.Url})",
        ];
    }

    // Only a private person's answer leaves out the Data Processing Agreement; no answer (no agreements) sends none anyway.
    private static bool IsBusiness(string? signedUpAs)
    {
        return signedUpAs != Platform.Storyteller.AgreementSignUps.Consumer;
    }

    private static string GetPossibleOrganizationName(string text)
    {
        var lowerKey = text.Trim().ToLowerInvariant();
        var normalizedKey = InvalidCharacterRegex.Replace(lowerKey, "_");
        return normalizedKey;
    }
}
