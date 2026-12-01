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
using Moq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// account register shows the agreements before the prompts, as creating the account accepts them, and sends the versions
// it showed. The SDK mock is strict, so a call the command should not make fails the test.
public class AccountRegisterCommandTests
{
    private const string LicenseUrl = "https://42for.software/legal/customer-license-agreement";
    private const string ProcessingUrl = "https://42for.software/legal/data-processing-agreement";

    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>(), MockUnixSupport.Path(@"C:\work"));
    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new(MockBehavior.Strict);
    private readonly List<int> _linesAtPrompts = [];
    private AccountCreate? _sent;

    public AccountRegisterCommandTests()
    {
        _accessApi.Setup(api => api.GetAccountAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        _authentication.Setup(authentication => authentication.GetSignedInUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignedInUser("user_01", "ada@example.com", "Ada"));

        var answers = new Queue<string>(["contoso", "payments"]);
        _console.Mock.Setup(console => console.Input(It.IsAny<InputOptions<string>>()))
            .Returns(() =>
            {
                _linesAtPrompts.Add(_console.Lines.Count);
                return answers.Dequeue();
            });
    }

    [Fact]
    public async Task Register_ShowsTheAgreementsBeforeThePrompts_AndSendsTheirVersions()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.2"));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            $"By creating the account, you accept the Customer License Agreement 0.1 ({LicenseUrl}) and the Data Processing Agreement 0.2 ({ProcessingUrl}).",
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
        ]);
        _linesAtPrompts.ShouldBe([1, 1]);
        _sent.ShouldNotBeNull();
        _sent.Organization.ShouldBe("contoso");
        _sent.Project.ShouldBe("payments");
        _sent.CustomerLicenseVersion.ShouldBe("0.1");
        _sent.DataProcessingVersion.ShouldBe("0.2");
    }

    // A deployment without agreements (a self-hosted one) answers 404: nothing to show or send.
    [Fact]
    public async Task Register_WithoutAgreements_ShowsNoLine_AndSendsNoVersions()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(404));
        Creates();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe([
            "! Account ada@example.com (Ada) has been created.",
            "Default project set to contoso.payments with default view.",
        ]);
        _sent.ShouldNotBeNull();
        _sent.CustomerLicenseVersion.ShouldBeNull();
        _sent.DataProcessingVersion.ShouldBeNull();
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

    // Another conflict (an account created meanwhile) and a failed read are Program's: its message, code and exit code.
    [Fact]
    public async Task Register_WithAnotherConflict_LeavesItToTheProgram()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Agreements("0.1", "0.1"));
        _accessApi.Setup(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(Error(409, "AccountExists"));

        var exception = await Should.ThrowAsync<ApiException>(() => Execute());

        exception.StatusCode.ShouldBe(409);
        _accessApi.Verify(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Register_WhenTheAgreementsCannotBeRead_AsksNothing()
    {
        _accessApi.Setup(api => api.GetAgreementsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(Error(500));

        var exception = await Should.ThrowAsync<ApiException>(() => Execute());

        exception.StatusCode.ShouldBe(500);
        _linesAtPrompts.ShouldBeEmpty();
        _accessApi.Verify(api => api.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static CurrentAgreements Agreements(string customerLicense, string dataProcessing)
    {
        return new CurrentAgreements
        {
            CustomerLicense = new AgreementDocument { Version = customerLicense, Url = LicenseUrl },
            DataProcessing = new AgreementDocument { Version = dataProcessing, Url = ProcessingUrl },
        };
    }

    private static ApiException Error(int statusCode, string? errorCode = null)
    {
        return AnnotationCommandFixture.Error(statusCode, errorCode, errorCode is null ? null : "The message of the API.");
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
        return new AccountRegisterCommand(_console.Object, _accessApi.Object, _authentication.Object, store).OnExecuteAsync();
    }
}
