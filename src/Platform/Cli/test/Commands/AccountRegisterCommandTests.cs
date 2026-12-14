using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands.Account;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.UnitTests.Configuration;
using _42.Platform.Storyteller.Sdk;
using Microsoft.Extensions.Options;
using Moq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// account register of a deployment with agreements asks how the person signs up and whether they are at least 18, then
// shows the agreements of that answer before the prompts, as creating the account accepts them, and sends the answer, the
// age and the versions it showed. The SDK mock is strict, so a call the command should not make fails the test.
public class AccountRegisterCommandTests
{
    private const string LicenseUrl = "https://42for.software/legal/customer-license-agreement";
    private const string ProcessingUrl = "https://42for.software/legal/data-processing-agreement";
    private const string PrivacyUrl = "https://42for.software/legal/privacy-policy";

    private const string SignUpQuestion = "How do you sign up?";
    private const string AgeQuestion = "Are you at least 18 years old?";
    private const string OrganizationQuestion = "Name of your organization";
    private const string ProjectQuestion = "Name of your project";

    private const string BusinessLine = $"By creating the account, you accept the Customer License Agreement 0.1 ({LicenseUrl}) and the Data Processing Agreement 0.2 ({ProcessingUrl}).";
    private const string ConsumerLine = $"By creating the account, you accept the Customer License Agreement 0.1 ({LicenseUrl}).";
    private const string PrivacyLine = $"The Privacy Policy says how we handle your personal data ({PrivacyUrl}).";

    private const string LocalApi = "http://localhost:7071/api";
    private const string DocumentationLine = "The documentation is at https://42for.net/platform/documentation/.";

    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>(), MockUnixSupport.Path(@"C:\work"));
    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new(MockBehavior.Strict);

    // Each prompt's message, with the number of lines written before it.
    private readonly List<(string Message, int Lines)> _prompts = [];
    private string _signedUpAs = "Business";
    private bool _isAdult = true;
    private SelectOptions<string>? _signUpOptions;
    private ConfirmOptions? _ageOptions;
    private AccountCreate? _sent;
    private string _baseUrl = LocalApi;
    private bool _showHelpLinks = true;

    public AccountRegisterCommandTests()
    {
        _accessApi.Setup(api => api.GetAccountAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        _authentication.Setup(authentication => authentication.GetSignedInUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignedInUser("user_01", "ada@example.com", "Ada"));

        _console.Mock.Setup(console => console.Select(It.IsAny<SelectOptions<string>>()))
            .Returns<SelectOptions<string>>(options =>
            {
                _signUpOptions = options;
                Prompted(options.Message);
                return _signedUpAs;
            });
        _console.Mock.Setup(console => console.Confirm(It.IsAny<ConfirmOptions>()))
            .Returns<ConfirmOptions>(options =>
            {
                _ageOptions = options;
                Prompted(options.Message);
                return _isAdult;
            });

        var answers = new Queue<string>(["contoso", "payments"]);
        _console.Mock.Setup(console => console.Input(It.IsAny<InputOptions<string>>()))
            .Returns<InputOptions<string>>(options =>
            {
                Prompted(options.Message);
                return answers.Dequeue();
            });
    }

    [Fact]
    public async Task Register_AsABusiness_ShowsBothAgreementsAfterTheQuestions_AndSendsBothVersions()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2", PrivacyUrl));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            BusinessLine,
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
            string.Empty,
            DocumentationLine,
        ]);
        _prompts.ShouldBe([(SignUpQuestion, 0), (AgeQuestion, 0), (OrganizationQuestion, 1), (ProjectQuestion, 1)]);
        _sent.ShouldNotBeNull();
        _sent.Organization.ShouldBe("contoso");
        _sent.Project.ShouldBe("payments");
        _sent.SignedUpAs.ShouldBe("Business");
        _sent.AgeConfirmed.ShouldBe(true);
        _sent.CustomerLicenseVersion.ShouldBe("0.1");
        _sent.DataProcessingVersion.ShouldBe("0.2");
    }

    // The items are the values the API takes; the person reads the answers of the wizard (CLA 1 and 2). As in the wizard,
    // nothing is preselected: the person picks the answer and types the age's answer.
    [Fact]
    public async Task Register_OffersBothAnswers_AndPreselectsNone()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2"));
        Creates();

        await Execute();

        _signUpOptions.ShouldNotBeNull();
        _signUpOptions.Items.ShouldBe(["Business", "Consumer"]);
        _signUpOptions.Items.Select(_signUpOptions.TextSelector).ShouldBe([
            "As a business (a company, a sole trader, or for my employer)",
            "As a private person (for myself, outside any business)",
        ]);
        _signUpOptions.DefaultValue.ShouldBeNull();
        _ageOptions.ShouldNotBeNull();
        _ageOptions.DefaultValue.ShouldBeNull();
    }

    // A private person accepts the Customer License Agreement alone; the Privacy Policy is linked when the API names one.
    [Theory]
    [InlineData(PrivacyUrl)]
    [InlineData(null)]
    public async Task Register_AsAPrivatePerson_ShowsTheLicenseAlone_AndSendsNoDataProcessingVersion(string? privacyPolicyUrl)
    {
        _signedUpAs = "Consumer";
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2", privacyPolicyUrl));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        string[] agreementLines = privacyPolicyUrl is null ? [ConsumerLine] : [ConsumerLine, PrivacyLine];
        _console.Lines.ShouldBe([
            .. agreementLines,
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
            string.Empty,
            DocumentationLine,
        ]);
        _prompts.ShouldBe([(SignUpQuestion, 0), (AgeQuestion, 0), (OrganizationQuestion, agreementLines.Length), (ProjectQuestion, agreementLines.Length)]);
        _sent.ShouldNotBeNull();
        _sent.SignedUpAs.ShouldBe("Consumer");
        _sent.AgeConfirmed.ShouldBe(true);
        _sent.CustomerLicenseVersion.ShouldBe("0.1");
        _sent.DataProcessingVersion.ShouldBeNull();
    }

    // A no to the age ends the registration before the agreements and the prompts: nothing is created or saved.
    [Theory]
    [InlineData("Business")]
    [InlineData("Consumer")]
    public async Task Register_UnderTheAge_CreatesNothing_AndEndsAsAborted(string signedUpAs)
    {
        _signedUpAs = signedUpAs;
        _isAdult = false;
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2", PrivacyUrl));

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldBe(["! You must be at least 18 to sign up."]);
        _prompts.ShouldBe([(SignUpQuestion, 0), (AgeQuestion, 0)]);
        _accessApi.Verify(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()), Times.Never);
        _fileSystem.File.Exists(UserSettingsStoreTests.SettingsPath).ShouldBeFalse();
    }

    // A deployment without agreements (a self-hosted one) answers 404: no question, nothing to show or send.
    [Fact]
    public async Task Register_WithoutAgreements_AsksNeitherQuestion_AndSendsNoAnswer()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
            string.Empty,
            DocumentationLine,
        ]);
        _prompts.ShouldBe([(OrganizationQuestion, 0), (ProjectQuestion, 0)]);
        _sent.ShouldNotBeNull();
        _sent.SignedUpAs.ShouldBeNull();
        _sent.AgeConfirmed.ShouldBeNull();
        _sent.CustomerLicenseVersion.ShouldBeNull();
        _sent.DataProcessingVersion.ShouldBeNull();
    }

    // After the account is created on the hosted platform: its admin UI, the exhibition and the documentation.
    [Theory]
    [InlineData("https://api.2s.42for.net/api")]
    [InlineData("HTTPS://API.2S.42FOR.NET/api/")]
    public async Task Register_OnTheHostedApi_EndsWithTheNextSteps(string baseUrl)
    {
        _baseUrl = baseUrl;
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
            string.Empty,
            "Next steps on the hosted 2S Platform:",
            "  Admin UI:       https://app.2s.42for.net",
            "  Exhibition:     https://exhibition.2s.42for.net (the live demo)",
            "  Documentation:  https://42for.net/platform/documentation/",
        ]);
        _console.Lines.ShouldAllBe(line => !line.Contains("account register"));
    }

    // Another platform (a local API, a deployment elsewhere, a look-alike host) has an admin UI sform does not know: only the
    // documentation, which fits every deployment.
    [Theory]
    [InlineData(LocalApi)]
    [InlineData("https://api.2s.42for.net.example.com/api")]
    [InlineData("http://api.2s.42for.net/api")]
    public async Task Register_OnAnotherApi_EndsWithTheDocumentationOnly(string baseUrl)
    {
        _baseUrl = baseUrl;
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        Creates();

        await Execute();

        _console.Lines.TakeLast(2).ShouldBe([string.Empty, DocumentationLine]);
        _console.Lines.ShouldNotContain(line => line.Contains("app.2s.42for.net") || line.Contains("exhibition"));
    }

    // general.showHelpLinks false: the account is created and the default project saved, without the links.
    [Theory]
    [InlineData("https://api.2s.42for.net/api")]
    [InlineData(LocalApi)]
    public async Task Register_WithoutHelpLinks_EndsWithTheDefaultProject(string baseUrl)
    {
        _baseUrl = baseUrl;
        _showHelpLinks = false;
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
        ]);
    }

    // Nothing was created: no next steps for a registered user, a declined age or changed agreements.
    [Fact]
    public async Task Register_OfARegisteredUser_WritesNoNextSteps()
    {
        _baseUrl = "https://api.2s.42for.net/api";
        _accessApi.Setup(api => api.GetAccountAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new _42.Platform.Storyteller.Sdk.Account { Id = "1", Name = "Ada", UserName = "ada@example.com" });

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(["! You are already registered as ada@example.com #1"]);
    }

    [Fact]
    public async Task Register_UnderTheAge_OnTheHostedApi_WritesNoNextSteps()
    {
        _baseUrl = "https://api.2s.42for.net/api";
        _isAdult = false;
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2"));

        await Execute();

        _console.Lines.ShouldBe(["! You must be at least 18 to sign up."]);
    }

    [Fact]
    public async Task Register_WithOutdatedVersions_OnTheHostedApi_WritesNoNextSteps()
    {
        _baseUrl = "https://api.2s.42for.net/api";
        _accessApi.SetupSequence(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Agreements("0.1", "0.1"))
            .ReturnsAsync(Agreements("0.2", "0.3"));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(409, "AgreementVersionsOutdated"));

        await Execute();

        _console.Lines.ShouldNotContain(line => line.Contains("Next steps") || line.Contains("documentation"));
    }

    // The agreements changed between the read and the create: the new ones are shown, and nothing was created.
    [Fact]
    public async Task Register_WithOutdatedVersions_ShowsTheNewOnes_AndAsksToRunAgain()
    {
        _accessApi.SetupSequence(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Agreements("0.1", "0.1"))
            .ReturnsAsync(Agreements("0.2", "0.3"));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(409, "AgreementVersionsOutdated"));

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.Skip(1).ShouldBe([
            "! The agreements changed while you were registering, so no account was created.",
            $"The current ones are the Customer License Agreement 0.2 ({LicenseUrl}) and the Data Processing Agreement 0.3 ({ProcessingUrl}).",
            "Review them, then run the command again.",
        ]);
        _console.Lines.ShouldAllBe(line => !line.Contains("account register"));
        _accessApi.Verify(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _fileSystem.File.Exists(UserSettingsStoreTests.SettingsPath).ShouldBeFalse();
    }

    // A private person reads only the new Customer License Agreement: the one their answer accepts.
    [Fact]
    public async Task Register_AsAPrivatePerson_WithOutdatedVersions_ShowsTheNewLicense_AndAsksToRunAgain()
    {
        _signedUpAs = "Consumer";
        _accessApi.SetupSequence(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Agreements("0.1", "0.1", PrivacyUrl))
            .ReturnsAsync(Agreements("0.2", "0.3", PrivacyUrl));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .Callback<AccountCreate, CancellationToken>((body, _) => _sent = body)
            .ThrowsAsync(Error(409, "AgreementVersionsOutdated"));

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.Skip(2).ShouldBe([
            "! The agreements changed while you were registering, so no account was created.",
            $"The current one is the Customer License Agreement 0.2 ({LicenseUrl}).",
            "Review it, then run the command again.",
        ]);
        _console.Lines.ShouldAllBe(line => !line.Contains("account register"));
        _sent.ShouldNotBeNull();
        _sent.SignedUpAs.ShouldBe("Consumer");
        _sent.DataProcessingVersion.ShouldBeNull();
        _fileSystem.File.Exists(UserSettingsStoreTests.SettingsPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Register_WithOutdatedVersions_OfADeploymentThatDroppedThem_AsksToRunAgain()
    {
        _accessApi.SetupSequence(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Agreements("0.1", "0.1"))
            .ThrowsAsync(Error(404));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(409, "AgreementVersionsOutdated"));

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.Skip(1).ShouldBe([
            "! The agreements changed while you were registering, so no account was created.",
            "Run the command again.",
        ]);
    }

    // Another conflict (an account created meanwhile), a SignUpIncomplete (not expected, as the answer and the age are sent)
    // and a failed read are Program's: its message, code and exit code.
    [Theory]
    [InlineData(409, "AccountExists")]
    [InlineData(400, "SignUpIncomplete")]
    public async Task Register_WithAnotherRefusal_LeavesItToTheProgram(int statusCode, string errorCode)
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.1"));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(statusCode, errorCode));

        var exception = await Should.ThrowAsync<ApiException>(() => Execute());

        exception.StatusCode.ShouldBe(statusCode);
        _accessApi.Verify(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Register_WhenTheAgreementsCannotBeRead_AsksNothing()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(500));

        var exception = await Should.ThrowAsync<ApiException>(() => Execute());

        exception.StatusCode.ShouldBe(500);
        _prompts.ShouldBeEmpty();
        _accessApi.Verify(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static CurrentAgreements Agreements(string customerLicense, string dataProcessing, string? privacyPolicyUrl = null)
    {
        return new CurrentAgreements
        {
            CustomerLicense = new AgreementDocument { Version = customerLicense, Url = LicenseUrl },
            DataProcessing = new AgreementDocument { Version = dataProcessing, Url = ProcessingUrl },
            PrivacyPolicyUrl = privacyPolicyUrl,
        };
    }

    private static ApiException Error(int statusCode, string? errorCode = null)
    {
        return AnnotationCommandFixture.Error(statusCode, errorCode, errorCode is null ? null : "The message of the API.");
    }

    private void Prompted(string message)
    {
        _prompts.Add((message, _console.Lines.Count));
    }

    private void Creates()
    {
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .Callback<AccountCreate, CancellationToken>((body, _) => _sent = body)
            .ReturnsAsync(new _42.Platform.Storyteller.Sdk.Account { Id = "1", Name = "Ada", UserName = "ada@example.com" });
    }

    private Task<int> Execute()
    {
        var store = new UserSettingsStore(_fileSystem, UserSettingsStoreTests.SettingsPath, UserSettingsStoreTests.LegacyPaths());
        return new AccountRegisterCommand(
            _console.Object,
            _accessApi.Object,
            _authentication.Object,
            store,
            Options.Create(new GeneralOptions { BaseUrl = _baseUrl, ShowHelpLinks = _showHelpLinks })).OnExecuteAsync();
    }
}
