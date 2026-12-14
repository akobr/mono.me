using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands;
using _42.Platform.Cli.Commands.Account;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Cli.UnitTests.Output;
using _42.Platform.Storyteller.Sdk;
using Microsoft.Extensions.Options;
using Moq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// The user sign-in of sform account: the device code prompt (text, the QR code, and the JSON line of
// SFORM_DEVICE_CODE_OUTPUT), -b with SFORM_BROWSER, -o, several organizations without a terminal, the exit codes of a
// failed sign-in, and the next steps after it (or the admin UI's onboarding for an account that does not exist yet).
public class AccountCommandSignInTests
{
    private const string HostedApi = "https://api.2s.42for.net/api";
    private const string LocalApi = "http://localhost:7071/api";
    private const string DocumentationLine = "The documentation is at https://42for.net/platform/documentation/.";
    private const string UnregisteredLine = "You account is not registered, to create a registration call sform account register command.";

    private static readonly string Home = MockUnixSupport.Path(@"C:\state\ada");

    private static readonly DeviceCodePrompt Prompt = new(
        "BCDF-GHJK",
        new Uri("https://auth.example.com/device"),
        new Uri("https://auth.example.com/device?user_code=BCDF-GHJK&x=1"),
        TimeSpan.FromSeconds(599));

    private static readonly SignedInUser Ada = new("user_01", "ada@example.com", "Ada Lovelace");

    private static readonly string[] HostedNextSteps =
    [
        string.Empty,
        "Next steps on the hosted 2S Platform:",
        "  Admin UI:       https://app.2s.42for.net",
        "  Exhibition:     https://exhibition.2s.42for.net (the live demo)",
        "  Documentation:  https://42for.net/platform/documentation/",
    ];

    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _accessApi = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new(MockBehavior.Strict);
    private readonly Mock<IBrowserLauncher> _browser = new(MockBehavior.Strict);
    private readonly Mock<IQrCodeWriter> _qrCode = new();
    private readonly Dictionary<string, string> _environment = new();
    private string? _baseUrl = LocalApi;
    private bool _showHelpLinks = true;

    public AccountCommandSignInTests()
    {
        _authentication
            .Setup(authentication => authentication.GetSignedInUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((SignedInUser?)null);
        _accessApi
            .Setup(api => api.GetAccountAsync())
            .ReturnsAsync(new _42.Platform.Storyteller.Sdk.Account
            {
                Id = "acc-7",
                Name = "Ada Lovelace",
                UserName = "ada@example.com",
                AccessMap = new Dictionary<string, AccountRole> { ["house.stored"] = AccountRole.Owner },
            });
    }

    [Fact]
    public async Task DeviceCode_PrintsTheAddressTheCodeTheCompleteAddressAndTheExpiry()
    {
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("To sign in, open https://auth.example.com/device and enter the code BCDF-GHJK.");
        _console.Lines.ShouldContain("Or open https://auth.example.com/device?user_code=BCDF-GHJK&x=1 with the code filled in.");
        _console.Lines.ShouldContain("The code expires in 10 minute(s).");
        _console.Lines.ShouldContain("! You have been logged in as ada@example.com");

        // No JSON line without SFORM_DEVICE_CODE_OUTPUT.
        _console.ErrorText.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("json")]
    [InlineData("JSON")]
    public async Task DeviceCode_WithJsonOutput_WritesOneJsonLineOnStandardError(string value)
    {
        _environment[SformVariables.DEVICE_CODE_OUTPUT] = value;
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.ErrorText.ShouldBe(
            """{"userCode":"BCDF-GHJK","verificationUri":"https://auth.example.com/device","verificationUriComplete":"https://auth.example.com/device?user_code=BCDF-GHJK&x=1","expiresIn":599}""" + "\n");
        _console.Lines.ShouldContain("The code expires in 10 minute(s).");
    }

    // A program reads the contract before any themed output (which, without a console, used to be where sform crashed).
    [Fact]
    public async Task DeviceCode_WithJsonOutput_WritesTheJsonLineBeforeTheHeader()
    {
        _environment[SformVariables.DEVICE_CODE_OUTPUT] = "json";
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);
        string? errorAtTheFirstDocument = null;
        _console.Mock
            .Setup(console => console.WriteExactDocument(It.IsAny<Alba.CsConsoleFormat.Document>()))
            .Callback(() => errorAtTheFirstDocument ??= _console.ErrorText);

        await Execute();

        errorAtTheFirstDocument.ShouldNotBeNull().ShouldStartWith("""{"userCode":"BCDF-GHJK",""");
    }

    [Fact]
    public async Task DeviceCode_WithAnotherOutputValue_WritesNoJson()
    {
        _environment[SformVariables.DEVICE_CODE_OUTPUT] = "text";
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);

        await Execute();

        _console.ErrorText.ShouldBeEmpty();
    }

    // The caption names the user code, so it stays in view with the QR code.
    [Fact]
    public async Task QrCode_OfTheCompleteAddress_NamesTheUserCode()
    {
        SignInShowing();
        string? caption = null;
        _qrCode
            .Setup(writer => writer.TryWrite(Prompt.VerificationUriComplete!, It.IsAny<object[]>()))
            .Callback<Uri, object[]>((_, elements) => caption = RecordingConsole.ToText(elements))
            .Returns(true);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        caption.ShouldBe("Or scan this QR code with your phone to open the page with the code BCDF-GHJK filled in:");
        _qrCode.Verify(writer => writer.TryWrite(It.IsAny<Uri>(), It.IsAny<object[]>()), Times.Once);
    }

    // Entra ID gives no complete address: the code opens the page, which asks for the user code.
    [Fact]
    public async Task QrCode_WithoutTheCompleteAddress_IsOfTheVerificationAddress()
    {
        var prompt = Prompt with { VerificationUriComplete = null };
        SignInShowing(prompt);
        string? caption = null;
        _qrCode
            .Setup(writer => writer.TryWrite(prompt.VerificationUri, It.IsAny<object[]>()))
            .Callback<Uri, object[]>((_, elements) => caption = RecordingConsole.ToText(elements))
            .Returns(true);

        await Execute();

        caption.ShouldBe("Or scan this QR code with your phone to open the page, then enter the code BCDF-GHJK there:");
    }

    // The code comes after the text of the prompt, which keeps its lines, and after the browser opens: it ends the prompt.
    [Fact]
    public async Task QrCode_InATerminal_FollowsTheTextOfThePrompt_AndHoldsTheCompleteAddress()
    {
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: false);
        string? outputAtTheBrowser = null;
        _browser
            .Setup(browser => browser.TryOpen(Prompt.VerificationUriComplete!))
            .Callback(() => outputAtTheBrowser = _console.OutputText)
            .Returns(true);

        var exitCode = await Execute(openBrowser: true, qrCode: Terminal(120, 40));

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        var expires = _console.Lines.ToList().IndexOf("The code expires in 10 minute(s).");
        var caption = _console.Lines.ToList().IndexOf("Or scan this QR code with your phone to open the page with the code BCDF-GHJK filled in:");
        _console.Lines.ShouldContain("To sign in, open https://auth.example.com/device and enter the code BCDF-GHJK.");
        _console.Lines.ShouldContain("Or open https://auth.example.com/device?user_code=BCDF-GHJK&x=1 with the code filled in.");
        expires.ShouldBeGreaterThanOrEqualTo(0);
        caption.ShouldBe(expires + 1);
        _console.OutputAtLines[caption].ShouldBe(0);
        QrCodeDecoder.Decode(QrCodeDecoder.LinesOf(_console.OutputText)).ShouldBe(Prompt.VerificationUriComplete!.AbsoluteUri);
        _browser.Verify(browser => browser.TryOpen(Prompt.VerificationUriComplete!), Times.Once);
        outputAtTheBrowser.ShouldBe(string.Empty);
    }

    // A browser that cannot start says so above the code, so nothing follows the code but the line where sform waits.
    [Fact]
    public async Task QrCode_FollowsTheNoticeOfABrowserThatCannotStart()
    {
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: false);
        _browser.Setup(browser => browser.TryOpen(It.IsAny<Uri>())).Returns(false);

        await Execute(openBrowser: true, qrCode: Terminal(120, 40));

        var lines = _console.Lines.ToList();
        var notice = lines.IndexOf("The browser could not be opened, please open the address manually.");
        notice.ShouldBe(lines.IndexOf("The code expires in 10 minute(s).") + 1);
        lines.IndexOf("Or scan this QR code with your phone to open the page with the code BCDF-GHJK filled in:").ShouldBe(notice + 1);
        _console.OutputAtLines[notice + 1].ShouldBe(0);
        _console.OutputAtLines[notice + 2].ShouldBe(_console.OutputText.Length);
    }

    // Without a code, no caption either: the prompt is the text alone.
    [Fact]
    public async Task QrCode_ThatCannotBeDrawn_LeavesTheTextAlone()
    {
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);
        _environment[SformVariables.QR_CODE] = "never";

        await Execute(qrCode: Terminal(120, 40));

        _console.Lines.ShouldNotContain(line => line.Contains("QR code"));
        _console.OutputText.ShouldBeEmpty();
        _console.Lines.ShouldContain("To sign in, open https://auth.example.com/device and enter the code BCDF-GHJK.");
    }

    // The contract for programs stays the first output: the JSON line is on standard error before the code is drawn.
    [Fact]
    public async Task QrCode_WithJsonOutput_ComesAfterTheJsonLine()
    {
        _environment[SformVariables.DEVICE_CODE_OUTPUT] = "json";
        SignInShowing();
        _console.UseInnerConsole(redirectedInput: true);
        string? errorAtTheCode = null;
        _qrCode
            .Setup(writer => writer.TryWrite(It.IsAny<Uri>(), It.IsAny<object[]>()))
            .Callback(() => errorAtTheCode = _console.ErrorText)
            .Returns(true);

        await Execute();

        errorAtTheCode.ShouldNotBeNull().ShouldStartWith("""{"userCode":"BCDF-GHJK",""");
    }

    [Fact]
    public async Task Browser_OpensTheCompleteAddress()
    {
        SignInShowing();
        _browser.Setup(browser => browser.TryOpen(Prompt.VerificationUriComplete!)).Returns(true);

        var exitCode = await Execute(openBrowser: true);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _browser.Verify(browser => browser.TryOpen(Prompt.VerificationUriComplete!), Times.Once);
        _console.Lines.ShouldNotContain("The browser could not be opened, please open the address manually.");
    }

    [Fact]
    public async Task Browser_ThatCannotBeStarted_SaysToOpenTheAddressAndTheSignInGoesOn()
    {
        SignInShowing();
        _browser.Setup(browser => browser.TryOpen(It.IsAny<Uri>())).Returns(false);

        var exitCode = await Execute(openBrowser: true);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("The browser could not be opened, please open the address manually.");
        _console.Lines.ShouldContain("! You have been logged in as ada@example.com");
    }

    [Fact]
    public async Task Browser_WithoutTheCompleteAddress_OpensTheVerificationAddress()
    {
        var prompt = Prompt with { VerificationUriComplete = null };
        SignInShowing(prompt);
        _browser.Setup(browser => browser.TryOpen(prompt.VerificationUri)).Returns(true);

        await Execute(openBrowser: true);

        _browser.Verify(browser => browser.TryOpen(prompt.VerificationUri), Times.Once);
    }

    [Fact]
    public async Task Organization_IsPassedToTheSignIn()
    {
        _authentication
            .Setup(authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                "org_02",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ada);

        var exitCode = await Execute(organization: " org_02 ");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
    }

    // -o is never ignored: a stored session of the organization asked for goes on, any other stops before any call.
    [Fact]
    public async Task Organization_OfTheStoredSession_GoesOn()
    {
        StoredSession(Ada with { OrganizationId = "org_02" });

        var exitCode = await Execute(organization: "ORG_02");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("! You are already logged in as ada@example.com");
    }

    [Theory]
    [InlineData("org_01", "! You are signed in as ada@example.com to the organization 'org_01', and -o|--organization asks for 'org_02'.")]
    [InlineData(null, "! You are signed in as ada@example.com without an organization, and -o|--organization asks for 'org_02'.")]
    public async Task Organization_OtherThanTheStoredSession_IsAWrongInput(string? stored, string line)
    {
        StoredSession(Ada with { OrganizationId = stored });

        var exitCode = await Execute(organization: "org_02");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldContain(line);
        _console.Lines.ShouldContain("Sign out with sform account logout, then sign in with -o.");
        _accessApi.Verify(api => api.GetAccountAsync(), Times.Never);
    }

    [Fact]
    public async Task SeveralOrganizations_OnRedirectedInput_AreListedWithTheOption_AndNothingIsAsked()
    {
        _console.UseInnerConsole(redirectedInput: true);
        _authentication
            .Setup(authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                null,
                It.IsAny<CancellationToken>()))
            .Returns<Func<DeviceCodePrompt, Task>, Func<IReadOnlyList<OrganizationChoice>, Task<string>>?, string?, CancellationToken>(
                async (onPrompt, select, _, _) =>
                {
                    await onPrompt(Prompt);
                    await select!([new OrganizationChoice("org_01", "Acme"), new OrganizationChoice("org_02", "Contoso")]);
                    return Ada;
                });

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.ErrorLines.ShouldBe(
        [
            "! sform cannot ask for the organization to sign in to: the input is redirected.",
            "  You belong to several organizations; pass one with -o|--organization <id>:",
            "    org_01  Acme",
            "    org_02  Contoso",
        ]);
        _console.Mock.Verify(console => console.Select(It.IsAny<SelectOptions<OrganizationChoice>>()), Times.Never);
        _accessApi.Verify(api => api.GetAccountAsync(), Times.Never);
    }

    [Fact]
    public async Task SeveralOrganizations_InATerminal_AreOffered()
    {
        _console.UseInnerConsole(redirectedInput: false);
        _console.Mock.Setup(console => console.Select(It.IsAny<SelectOptions<OrganizationChoice>>())).Returns(new OrganizationChoice("org_02", "Contoso"));
        string? chosen = null;
        _authentication
            .Setup(authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                null,
                It.IsAny<CancellationToken>()))
            .Returns<Func<DeviceCodePrompt, Task>, Func<IReadOnlyList<OrganizationChoice>, Task<string>>?, string?, CancellationToken>(
                async (_, select, _, _) =>
                {
                    chosen = await select!([new OrganizationChoice("org_01", "Acme"), new OrganizationChoice("org_02", "Contoso")]);
                    return Ada;
                });

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        chosen.ShouldBe("org_02");
    }

    [Theory]
    [InlineData(AuthenticationFailureReason.Denied, ExitCodes.WARNING_UNAUTHORIZED_ACCESS, "! The sign-in was declined.")]
    [InlineData(AuthenticationFailureReason.Configuration, ExitCodes.ERROR_WRONG_INPUT, "! You are not a member of the organization 'org_99'.")]
    [InlineData(AuthenticationFailureReason.ServiceError, ExitCodes.ERROR_SERVICE_FAILURE, "! The log in operation failed, please try it again later.")]
    [InlineData(AuthenticationFailureReason.Expired, ExitCodes.ERROR_WRONG_INPUT, "! The sign-in code expired before the sign-in was completed, please try it again.")]
    [InlineData(AuthenticationFailureReason.Cancelled, ExitCodes.ERROR_WRONG_INPUT, "! The log in operation has been cancelled, please try it again later.")]
    public async Task FailedSignIn_EndsWithTheCodeOfItsReason(AuthenticationFailureReason reason, int expectedExitCode, string line)
    {
        _authentication
            .Setup(authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AuthenticationException(reason, "You are not a member of the organization 'org_99'."));

        var exitCode = await Execute(organization: "org_99");

        exitCode.ShouldBe(expectedExitCode);
        _console.Lines.ShouldContain(line);
        _accessApi.Verify(api => api.GetAccountAsync(), Times.Never);
    }

    [Fact]
    public async Task FileTokenStore_WithHome_IsAnnounced()
    {
        _environment[SformVariables.TOKEN_STORE] = "file";
        SignInShowing();

        await Execute(home: Home);

        _console.Lines.ShouldContain($"! The session is kept unencrypted in {Home} (SFORM_TOKEN_STORE=file); keep the folder private.");
    }

    [Fact]
    public async Task FileTokenStore_WithoutHome_IsIgnoredWithAWarning()
    {
        _environment[SformVariables.TOKEN_STORE] = "file";
        SignInShowing();

        await Execute();

        _console.Lines.ShouldContain("! SFORM_TOKEN_STORE=file is ignored without SFORM_HOME; the session is kept in the protected store.");
    }

    [Fact]
    public async Task NoTokenStoreVariable_NoNotice()
    {
        SignInShowing();

        await Execute(home: Home);

        _console.Lines.ShouldNotContain(line => line.Contains("SFORM_TOKEN_STORE"));
    }

    // A sign-in on the hosted platform ends with where to go next, after the default project.
    [Fact]
    public async Task NextSteps_AfterANewSignIn_OnTheHostedApi_FollowTheDefaultProject()
    {
        _baseUrl = HostedApi;
        SignInShowing();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.TakeLast(HostedNextSteps.Length + 2).ShouldBe([
            "Default project set to house.stored with default view.",
            "You can change it by command sform account set.",
            .. HostedNextSteps,
        ]);
        _console.Lines.ShouldAllBe(line => !line.Contains("account register"));
        _qrCode.Verify(writer => writer.TryWrite(HostedPlatform.AdminUi, It.IsAny<object[]>()), Times.Never);
    }

    // Without a default project the exit code stays 43: the next steps follow the hint to set one.
    [Fact]
    public async Task NextSteps_AfterANewSignIn_WithoutADefaultProject_FollowTheHint()
    {
        _baseUrl = HostedApi;
        SignInShowing();

        var exitCode = await Execute(defaults: new AccessDefaultOptions());

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines.TakeLast(HostedNextSteps.Length + 1).ShouldBe([
            "! No default project is set, please call sform account set command.",
            .. HostedNextSteps,
        ]);
        _console.Lines.ShouldAllBe(line => !line.Contains("account register"));
    }

    // Another platform (a local API, a deployment elsewhere, a look-alike host) has an admin UI sform does not know.
    [Theory]
    [InlineData(LocalApi)]
    [InlineData("https://api.2s.42for.net.example.com/api")]
    [InlineData(null)]
    public async Task NextSteps_AfterANewSignIn_OnAnotherApi_AreTheDocumentation(string? baseUrl)
    {
        _baseUrl = baseUrl;
        SignInShowing();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.TakeLast(3).ShouldBe([
            "You can change it by command sform account set.",
            string.Empty,
            DocumentationLine,
        ]);
        _console.Lines.ShouldNotContain(line => line.Contains("app.2s.42for.net") || line.Contains("exhibition"));
    }

    // A stored session ("already logged in") ends with the same links, with or without a default project.
    [Fact]
    public async Task NextSteps_AfterAStoredSession_FollowTheDefaultProject()
    {
        _baseUrl = HostedApi;
        StoredSession(Ada);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("! You are already logged in as ada@example.com");
        _console.Lines.TakeLast(HostedNextSteps.Length + 1).ShouldBe([
            "You can change it by command sform account set.",
            .. HostedNextSteps,
        ]);
        _authentication.Verify(
            authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task NextSteps_AfterAStoredSession_WithoutADefaultProject_FollowTheHint()
    {
        _baseUrl = HostedApi;
        StoredSession(Ada);

        var exitCode = await Execute(defaults: new AccessDefaultOptions());

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines.TakeLast(HostedNextSteps.Length + 1).ShouldBe([
            "! No default project is set, please call sform account set command.",
            .. HostedNextSteps,
        ]);
    }

    // general.showHelpLinks false: no links after any sign-in, on the hosted API or any other.
    [Theory]
    [InlineData(HostedApi, false)]
    [InlineData(HostedApi, true)]
    [InlineData(LocalApi, false)]
    public async Task NextSteps_WithoutHelpLinks_AreLeftOut(string baseUrl, bool storedSession)
    {
        _baseUrl = baseUrl;
        _showHelpLinks = false;

        if (storedSession)
        {
            StoredSession(Ada);
        }
        else
        {
            SignInShowing();
        }

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines[^1].ShouldBe("You can change it by command sform account set.");
        _console.Lines.ShouldNotContain(line => line.Contains("Next steps") || line.Contains("documentation") || line.Contains("42for.net"));
    }

    [Fact]
    public async Task NextSteps_WithoutHelpLinks_AndWithoutADefaultProject_AreLeftOut()
    {
        _baseUrl = HostedApi;
        _showHelpLinks = false;
        StoredSession(Ada);

        var exitCode = await Execute(defaults: new AccessDefaultOptions());

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines[^1].ShouldBe("! No default project is set, please call sform account set command.");
    }

    // general.showHelpLinks false: the unregistered sentence alone, without the onboarding, the documentation or a QR code.
    [Fact]
    public async Task Unregistered_WithoutHelpLinks_IsTheSentenceAlone()
    {
        _baseUrl = HostedApi;
        _showHelpLinks = false;
        Unregistered();
        StoredSession(Ada);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines[^1].ShouldBe(UnregisteredLine);
        _qrCode.Verify(writer => writer.TryWrite(It.IsAny<Uri>(), It.IsAny<object[]>()), Times.Never);
    }

    // The sentence keeps its words (the automation tests and scripts read it); on the hosted platform the admin UI's onboarding
    // follows, then the documentation, and last the QR code of the admin UI.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unregistered_OnTheHostedApi_OffersTheAdminUi(bool storedSession)
    {
        _baseUrl = HostedApi;
        Unregistered();

        if (storedSession)
        {
            StoredSession(Ada);
        }
        else
        {
            SignInShowing();
        }

        string? caption = null;
        _qrCode
            .Setup(writer => writer.TryWrite(HostedPlatform.AdminUi, It.IsAny<object[]>()))
            .Callback<Uri, object[]>((_, elements) => caption = RecordingConsole.ToText(elements))
            .Returns(true);

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines.TakeLast(4).ShouldBe([
            UnregisteredLine,
            "Or create it in the admin UI at https://app.2s.42for.net; its onboarding also offers the exhibition.",
            "Then choose your default project with sform account set.",
            DocumentationLine,
        ]);
        caption.ShouldBe("To open the admin UI on your phone, scan this QR code:");
        _qrCode.Verify(writer => writer.TryWrite(HostedPlatform.AdminUi, It.IsAny<object[]>()), Times.Once);
    }

    [Fact]
    public async Task Unregistered_OnAnotherApi_IsTheSentenceAndTheDocumentation()
    {
        Unregistered();
        SignInShowing();

        var exitCode = await Execute();

        exitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        _console.Lines.TakeLast(2).ShouldBe([UnregisteredLine, DocumentationLine]);
        _qrCode.Verify(writer => writer.TryWrite(HostedPlatform.AdminUi, It.IsAny<object[]>()), Times.Never);
    }

    // In a terminal the QR code of the admin UI ends the output, after the documentation, and holds its address.
    [Fact]
    public async Task Unregistered_InATerminal_DrawsTheQrCodeOfTheAdminUi()
    {
        _baseUrl = HostedApi;
        Unregistered();
        StoredSession(Ada);
        _console.UseInnerConsole(redirectedInput: false);

        await Execute(qrCode: Terminal(120, 40));

        _console.Lines.TakeLast(3).ShouldBe([
            "Then choose your default project with sform account set.",
            DocumentationLine,
            "To open the admin UI on your phone, scan this QR code:",
        ]);
        _console.OutputAtLines[^1].ShouldBe(0);
        QrCodeDecoder.Decode(QrCodeDecoder.LinesOf(_console.OutputText)).ShouldBe("https://app.2s.42for.net/");
    }

    private void StoredSession(SignedInUser user)
    {
        _authentication
            .Setup(authentication => authentication.GetSignedInUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
    }

    private void Unregistered()
    {
        _accessApi.Setup(api => api.GetAccountAsync()).ThrowsAsync(AnnotationCommandFixture.Error(404));
    }

    private void SignInShowing(DeviceCodePrompt? prompt = null)
    {
        _authentication
            .Setup(authentication => authentication.LoginWithDeviceCodeAsync(
                It.IsAny<Func<DeviceCodePrompt, Task>>(),
                It.IsAny<Func<IReadOnlyList<OrganizationChoice>, Task<string>>?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<DeviceCodePrompt, Task>, Func<IReadOnlyList<OrganizationChoice>, Task<string>>?, string?, CancellationToken>(
                async (onPrompt, _, _, _) =>
                {
                    await onPrompt(prompt ?? Prompt);
                    return Ada;
                });
    }

    // The real writer in a console of the size, which takes escape codes.
    private QrCodeWriter Terminal(int columns, int rows)
    {
        return new QrCodeWriter(
            _console.Object,
            Environment(),
            new QrCodeTerminal(() => true, () => columns, () => rows, () => true, name => _environment.GetValueOrDefault(name)));
    }

    private SformEnvironment Environment(string? home = null)
    {
        var paths = CliPaths.Create(new MockFileSystem(), home, MockUnixSupport.Path(@"C:\tools\sform"), () => MockUnixSupport.Path(@"C:\Users\ada"));
        return SformEnvironment.FromEnvironment(name => _environment.GetValueOrDefault(name), paths);
    }

    private Task<int> Execute(
        bool openBrowser = false,
        string? organization = null,
        string? home = null,
        IQrCodeWriter? qrCode = null,
        AccessDefaultOptions? defaults = null)
    {
        var fileSystem = new MockFileSystem();
        var paths = CliPaths.Create(fileSystem, home, MockUnixSupport.Path(@"C:\tools\sform"), () => MockUnixSupport.Path(@"C:\Users\ada"));
        var machine = TestMachines.Create(new Dictionary<string, string>(), fileSystem, new ScriptedHttpHandler());
        var stored = Options.Create(defaults ?? new AccessDefaultOptions { OrganizationName = "house", ProjectName = "stored" });
        var command = new AccountCommand(
            _console.Object,
            _accessApi.Object,
            _authentication.Object,
            stored,
            machine,
            new CommandContext(stored, machine),
            SformEnvironment.FromEnvironment(name => _environment.GetValueOrDefault(name), paths),
            _browser.Object,
            qrCode ?? _qrCode.Object,
            Options.Create(new GeneralOptions { BaseUrl = _baseUrl!, ShowHelpLinks = _showHelpLinks }))
        {
            OpenBrowser = openBrowser,
            Organization = organization,
        };

        return command.OnExecuteAsync();
    }
}
