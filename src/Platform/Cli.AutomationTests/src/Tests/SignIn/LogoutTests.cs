using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Platform.Cli.AutomationTests.Running.Terminal;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.SignIn;

// Logout and Registration: sform account logout and sform account register, in homes of the test's own.
[Area(Area.SignIn)]
public sealed class LogoutTests : CliTest
{
    // The registration tests share the one unregistered pool user, and only SGN-OUT-04 registers it: the two that create
    // nothing run before it in a run of all three (keyed, so one at a time, in Order).
    private const string RegistrationUser = "registration-user";

    // The agreements line of account register after the answer as a business; as in ExpectAsync, white space may be missing
    // or wrapped on the screen.
    private static readonly Regex AgreementsLine = new(
        @"By\s*creating\s*the\s*account,\s*you\s*accept\s*the\s*Customer\s*License\s*Agreement\s*[^\s(]+\s*\(\s*https?://[^)]+\)\s*and\s*the\s*Data\s*Processing\s*Agreement\s*[^\s(]+\s*\(\s*https?://[^)]+\)\.",
        RegexOptions.CultureInvariant);

    // The agreements line of account register after the answer as a private person: the Customer License Agreement alone,
    // the sentence ending after its link.
    private static readonly Regex CustomerLicenseOnlyLine = new(
        @"By\s*creating\s*the\s*account,\s*you\s*accept\s*the\s*Customer\s*License\s*Agreement\s*[^\s(]+\s*\(\s*https?://[^)]+\)\.",
        RegexOptions.CultureInvariant);

    // The line after it when the target names a privacy policy (Legal:PrivacyPolicyUrl), or the organization prompt that
    // follows either way.
    private static readonly Regex PrivacyPolicyOrOrganization = new(
        @"The\s*Privacy\s*Policy\s*says\s*how\s*we\s*handle\s*your\s*personal\s*data\s*\(\s*https?://[^)]+\)\.|Name\s*of\s*your\s*organization",
        RegexOptions.CultureInvariant);

    // The first question of account register: how the person signs up on a target with agreements, the organization
    // otherwise.
    private static readonly Regex FirstRegisterQuestion = new(
        @"How\s*do\s*you\s*sign\s*up\?|Name\s*of\s*your\s*organization",
        RegexOptions.CultureInvariant);

    // What only the answer as a business brings, what the agreements bring, and what follows them.
    private static readonly Regex DataProcessingAgreement = new(@"Data\s*Processing\s*Agreement", RegexOptions.CultureInvariant);
    private static readonly Regex AgreementsSentence = new(@"By\s*creating\s*the\s*account", RegexOptions.CultureInvariant);
    private static readonly Regex OrganizationPrompt = new(@"Name\s*of\s*your\s*organization", RegexOptions.CultureInvariant);
    private static readonly Regex AccountCreated = new(@"has\s*been\s*created", RegexOptions.CultureInvariant);

    // SGN-OUT-01: account logout removes the session, and the next command is refused.
    // After a sign-in as in SGN-DEV-01 in an empty home, sform account logout says "You have been logged out from account:
    // <name>" (the name of the account header) and ends with 0, and the home's token store is empty; sform story -p
    // <org>.<project> then calls the API without a token and ends with 44 and "You are not authorized to execute the command
    // or you don't have access to requested resources."
    [Test]
    [TestCase(246)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Covers("account logout")]
    public async Task Logout_SignedIn_RemovesSession()
    {
        await Step(1, "Sign in with the organization");
        var signIn = await SignInAsync();
        var name = SignInOutput.AccountNameOf(signIn.Result, User.Email);
        await Assert.That(Home.HasSession).IsTrue();

        await Step(2, "Run sform account logout");
        (await Sform("account", "logout"))
            .ShouldSucceed()
            .ShouldContain($"You have been logged out from account: {name}");
        await Assert.That(StoredSession()).IsNull();

        await Step(3, "Run sform story");
        (await Sform(InProject("story")))
            .ShouldExitWith(CliExit.Unauthorized)
            .ShouldContain(GeneralRefusal);
    }

    // SGN-OUT-02: account logout without a session or with machine credentials changes nothing and exits 0.
    // In an empty home, sform account logout says "No account is logged in this CLI instance." and ends with 0. With the
    // variables of an API key machine (a made-up key of the target project: logout calls nothing for a machine) it says "sform
    // uses the machine credentials in STORYTELLER_API_KEY. Nothing is stored, so there is nothing to log out; unset the
    // variables to sign in as a user." and ends with 0, the key in no output.
    [Test]
    [TestCase(248)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Covers("account logout")]
    public async Task Logout_NoSessionOrMachine_NothingToDo()
    {
        await Step(1, "Run sform account logout in an empty home");
        (await Sform("account", "logout"))
            .ShouldSucceed()
            .ShouldContain("No account is logged in this CLI instance.");
        await Assert.That(Home.HasSession).IsFalse();

        var apiKey = SignInOutput.MadeUpApiKey(Target.ProjectKey, CliData.MachineName(), CliData.SecretValue());
        var machine = MachineCredentials.ForApiKey(apiKey, Target.BaseUrl ?? string.Empty, Target.ProjectKey, name: "a made-up API key machine");

        await Step(2, "Run sform account logout as a machine");
        (await Sform(AsMachine(machine), "account", "logout"))
            .ShouldSucceed()
            .ShouldContain($"sform uses the machine credentials in {MachineCredentials.ApiKeyVariable}. Nothing is stored, so there is nothing to log out; unset the variables to sign in as a user.")
            .ShouldNotContain(apiKey)
            .ShouldNotContain(apiKey, SformStream.StdErr);
    }

    // SGN-OUT-03: account register for a registered user says so and exits 0; without a sign-in the API refuses it with
    // exit 44.
    // After a sign-in as in SGN-DEV-01, sform account register says "You are already registered as <email> #<id>" (the id of
    // the sign-in's summary) and ends with 0 without a prompt; in another, empty home sform account register calls the API
    // without a token and ends with 44 and "You are not authorized to execute the command or you don't have access to
    // requested resources."
    [Test]
    [TestCase(249)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Covers("account register")]
    public async Task Register_RegisteredOrSignedOut_Reports()
    {
        await Step(1, "Sign in with the organization");
        var signIn = await SignInAsync();
        var accountId = AccountOutput.AccountIdOf(signIn.Result);

        await Step(2, "Run sform account register");
        (await Sform("account", "register"))
            .ShouldSucceed()
            .ShouldContain($"You are already registered as {User.Email} #{accountId}", comparison: StringComparison.OrdinalIgnoreCase)
            .ShouldNotContain("cannot ask for", SformStream.StdErr);

        await Step(3, "Run sform account register in an empty home");
        var signedOut = FreshHome();
        (await Sform(new SformRunOptions { Home = signedOut, Label = "in an empty home" }, "account", "register"))
            .ShouldExitWith(CliExit.Unauthorized)
            .ShouldContain(GeneralRefusal);
        await Assert.That(signedOut.HasSession).IsFalse();
    }

    // SGN-OUT-04: account register creates the account, the first project and the default project of a new user; on
    // redirected input it stops at the prompt.
    // The unregistered pool user the target marks for registration signs in (sform account: "You account is not registered",
    // 43). sform account register on redirected input ends with 43 at the prompt and creates nothing (no default project);
    // stderr says "! sform cannot ask for the organization and the project of the new account: the input is redirected." and
    // "Run sform account register in a terminal." In a terminal, sform account register asks for the organization and the
    // project, answered with generated names: "Account <email> (<name>) has been created." and "Default project set to
    // <org>.<project> with default view.", and sform.settings.json names them. On a target with agreements, sform first asks
    // "How do you sign up?", answered "As a business (a company, a sole trader, or for my employer)", and "Are you at least
    // 18 years old?", answered yes; then the line "By creating the account, you accept the Customer License Agreement
    // <version> (<url>) and the Data Processing Agreement <version> (<url>)." comes before the organization prompt.
    [Test]
    [TestCase(250)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Terminal]
    [RequiresFeature(CliFeatures.Registration)]
    [Covers("account register")]
    [NotInParallel(RegistrationUser, Order = 2)]
    public async Task Register_NewUser_CreatesAccountAndProject()
    {
        var signIn = await SignInAsync();
        signIn.Result.ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldContain("You account is not registered, to create a registration call sform account register command.");

        await Step(1, "Run sform account register with the input redirected");
        (await Sform("account", "register"))
            .ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldContain("! sform cannot ask for the organization and the project of the new account: the input is redirected.", SformStream.StdErr)
            .ShouldContain("Run sform account register in a terminal.", SformStream.StdErr)
            .ShouldNotContain("has been created");
        await Assert.That(Home.HasDefaultProject).IsFalse();

        await Step(2, "Run sform account register in a terminal and answer the prompts");
        var organization = CliData.Slug("org");
        var project = CliData.ProjectName();
        await using var terminal = await StartSformInTerminal("account", "register");

        // The test can't tell whether the target has agreements; one with agreements asks first how the person signs up.
        // The test answers as a business (no answer is preselected: Down picks the first), confirms the age, and expects
        // both agreements with their versions and links before the organization.
        var firstQuestion = await terminal.ExpectAsync(FirstRegisterQuestion);
        if (firstQuestion.Value.StartsWith("How", StringComparison.Ordinal))
        {
            await terminal.ExpectAsync("As a business (a company, a sole trader, or for my employer)");
            await terminal.SendKeyAsync(TerminalKey.Down);
            await terminal.SendKeyAsync(TerminalKey.Enter);
            await terminal.ExpectAsync("Are you at least 18 years old?");
            await terminal.SendLineAsync("y");
            await terminal.ExpectAsync(AgreementsLine);
            await terminal.ExpectAsync("Name of your organization");
        }

        await terminal.SendLineAsync(organization);
        await terminal.ExpectAsync("Name of your project");
        await terminal.SendLineAsync(project);
        await terminal.ExpectAsync(new Regex($@"Account\s*{Regex.Escape(User.Email)}\s*\(.+\)\s*has\s*been\s*created\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        await terminal.ExpectAsync($"Default project set to {organization}.{project} with default view.");
        (await terminal.WaitForExitAsync()).ShouldSucceed();

        await Assert.That(Home.AccessSetting("organizationName")).IsEqualTo(organization);
        await Assert.That(Home.AccessSetting("projectName")).IsEqualTo(project);
        await Assert.That(Home.AccessSetting("viewName")).IsEqualTo("default");
    }

    // SGN-OUT-05: account register as a private person names the Customer License Agreement and the Privacy Policy without
    // the Data Processing Agreement.
    // The unregistered pool user signs in in a fresh home, on a target with agreements. In a terminal, sform account register
    // asks "How do you sign up?" (nothing preselected), answered "As a private person (for myself, outside any business)"
    // (Down twice, then Enter), and "Are you at least 18 years old?", answered y; then "By creating the account, you accept
    // the Customer License Agreement <version> (<url>)." and, when the target names one, "The Privacy Policy says how we
    // handle your personal data (<url>)." come before the prompt "Name of your organization", with no Data Processing
    // Agreement. Ctrl+C at the organization prompt ends sform (Sharprompt ends the process with 1) without "has been
    // created", and sform account still says the account is not registered (43). Nothing is created, so it can run again.
    [Test]
    [TestCase(519)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Terminal]
    [RequiresFeature(CliFeatures.Registration)]
    [Covers("account register")]
    [NotInParallel(RegistrationUser, Order = 1)]
    public async Task Register_PrivatePerson_NamesLicenseAndPrivacyPolicy()
    {
        await using var terminal = await StartRegistrationWithAgreementsAsync();

        await terminal.ExpectAsync("As a private person (for myself, outside any business)");
        await terminal.SendKeyAsync(TerminalKey.Down, times: 2);
        await terminal.SendKeyAsync(TerminalKey.Enter);
        await terminal.ExpectAsync("Are you at least 18 years old?");
        await terminal.SendLineAsync("y");
        await terminal.ExpectAsync(CustomerLicenseOnlyLine);
        var next = await terminal.ExpectAsync(PrivacyPolicyOrOrganization);
        if (next.Value.StartsWith("The", StringComparison.Ordinal))
        {
            await terminal.ExpectAsync(OrganizationPrompt);
        }

        // Sharprompt reads Ctrl+C as a key and ends the process with Environment.Exit(1) (Prompt.ThrowExceptionOnCancel is
        // off in sform): no "Total mayhem", but the code is 1.
        await terminal.SendKeyAsync(TerminalKey.CtrlC);
        (await terminal.WaitForExitAsync())
            .ShouldExitWith(1)
            .ShouldNotMatch(DataProcessingAgreement)
            .ShouldNotMatch(AccountCreated)
            .ShouldNotContain("Total mayhem");

        await ShouldStillBeUnregisteredAsync();
    }

    // SGN-OUT-06: account register ends with exit 40 and creates nothing when the person is not at least 18.
    // The unregistered pool user signs in in a fresh home, on a target with agreements. In a terminal, sform account register
    // asks "How do you sign up?", answered "As a business (a company, a sole trader, or for my employer)" (Down, then Enter),
    // and "Are you at least 18 years old?", answered n: "! You must be at least 18 to sign up." and exit 40, with no
    // agreements line and no organization prompt. sform account then still says the account is not registered (43).
    [Test]
    [TestCase(520)]
    [UserRole(Role.Any)]
    [FreshSignIn]
    [Terminal]
    [RequiresFeature(CliFeatures.Registration)]
    [Covers("account register")]
    [NotInParallel(RegistrationUser, Order = 1)]
    public async Task Register_UnderEighteen_EndsWithoutAccount()
    {
        await using var terminal = await StartRegistrationWithAgreementsAsync();

        await terminal.ExpectAsync("As a business (a company, a sole trader, or for my employer)");
        await terminal.SendKeyAsync(TerminalKey.Down);
        await terminal.SendKeyAsync(TerminalKey.Enter);
        await terminal.ExpectAsync("Are you at least 18 years old?");
        await terminal.SendLineAsync("n");
        await terminal.ExpectAsync("! You must be at least 18 to sign up.");
        (await terminal.WaitForExitAsync())
            .ShouldExitWith(CliExit.Aborted)
            .ShouldNotMatch(AgreementsSentence)
            .ShouldNotMatch(OrganizationPrompt)
            .ShouldNotMatch(AccountCreated);

        await ShouldStillBeUnregisteredAsync();
    }

    // Signs the unregistered pool user in (sform account: 43, not registered) and starts sform account register in a
    // terminal, at the question "How do you sign up?". A target without agreements asks for the organization first: the
    // test cancels that prompt, so nothing is created, and skips, as the case has nothing to check there.
    private async Task<SformProcess> StartRegistrationWithAgreementsAsync()
    {
        var signIn = await SignInAsync();
        signIn.Result.ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldContain("You account is not registered, to create a registration call sform account register command.");

        var terminal = await StartSformInTerminal("account", "register");
        var firstQuestion = await terminal.ExpectAsync(FirstRegisterQuestion);
        if (firstQuestion.Value.StartsWith("How", StringComparison.Ordinal))
        {
            return terminal;
        }

        await using (terminal)
        {
            await terminal.SendKeyAsync(TerminalKey.CtrlC);
            await terminal.WaitForExitAsync();
        }

        Skip.Test("The target asks for no agreements (GET v1/access/agreements answers 404), so account register asks neither how the person signs up nor the age.");
        throw new UnreachableException();
    }

    // sform account in the home: the account is still not registered (43), and no default project was set.
    private async Task ShouldStillBeUnregisteredAsync()
    {
        (await Sform("account"))
            .ShouldExitWith(CliExit.InteractionNeeded)
            .ShouldContain("You account is not registered, to create a registration call sform account register command.");
        await Assert.That(Home.HasDefaultProject).IsFalse();
    }

    // The stored AuthKit session of the home: its text when the token store holds one, null when the store is empty (the
    // file removed, or left without content).
    private string? StoredSession()
    {
        var text = Home.ReadText(SformHome.AuthKitSessionFileName);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
