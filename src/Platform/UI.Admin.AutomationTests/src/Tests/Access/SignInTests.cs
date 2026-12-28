using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// Sign In and Account: signing in and out, the login, callback and unsupported pages, the Account page and a new
// user's onboarding, whose tests are in SignInTests.Onboarding.cs.
[Area(Area.Access)]
public sealed partial class SignInTests : PlatformTest
{
    // The model of SignIn_LoginPage_HandlesReturnPathAndErrors (JsonModels).
    public static IEnumerable<TestDataRow<LoginAddressModel>> LoginAddresses()
        => JsonModels.Read<LoginAddressModel>(typeof(SignInTests), nameof(SignIn_LoginPage_HandlesReturnPathAndErrors));

    // ACC-SGN-01: A signed-in user sees the organizations and the target project.
    // The context starts signed in (the cached sign-in of the pool user, or the mock's user): /orgs lists the default
    // organization with its default project.
    [Test]
    [Elementary]
    [TestCase(1)]
    [NoInputModel("It only opens the Organizations page and looks at the card of the target's organization.")]
    public async Task SignIn_ShowsOrganizations()
    {
        var organizations = new OrganizationsPage(App, Routes);
        await Step(1, "Open the Organizations page");
        await organizations.OpenAsync();

        await Expect(organizations.Heading).ToBeVisibleAsync();
        await Expect(App.UserMenu).ToBeVisibleAsync();
        await Step(2, "Look at the target organization's card");
        await Expect(organizations.Organization(Target.Organization)).ToBeVisibleAsync();
        await Expect(organizations.Project(Target.Organization, Target.Project)).ToBeVisibleAsync();
    }

    // ACC-SGN-02: Signing out shows the sign-in page, and Continue with AuthKit signs in again.
    // Sign out from the user menu lands on /login, signed out; Continue with AuthKit signs in again (the mock at once,
    // a deployed target on the AuthKit hosted page), through /callback, and '/' opens the last context, the target
    // view's annotations, as the same user.
    [Test]
    [TestCase(12)]
    [NoInputModel("It only opens Annotations, signs out and signs in again as the same user.")]
    public async Task SignIn_SignOutAndContinue_ReturnsToLastProject()
    {
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the target view's Annotations");
        await annotations.OpenAsync();
        var name = await App.SignedInNameAsync();

        await Step(2, "Open the user menu");
        await App.OpenUserMenuAsync();
        foreach (var item in new[] { "Account", "Organizations", "Keyboard shortcuts", "Sign out" })
        {
            await Expect(App.UserMenuItem(item)).ToBeVisibleAsync();
        }

        await Step(3, "Click \"Sign out\"");
        await App.ClickSignOutAsync();
        var login = new LoginPage(App);
        await Expect(login.Heading).ToBeVisibleAsync();
        await Expect(login.Intro).ToBeVisibleAsync();
        await Expect(login.ContinueWithAuthKit).ToBeVisibleAsync();
        await Expect(App.UserMenu).ToHaveCountAsync(0);
        await Expect(login.SignedInText).ToHaveCountAsync(0);

        await Step(4, "Click \"Continue with AuthKit\" and sign in");
        var navigations = RecordMainFrameNavigations();
        await login.ContinueWithAuthKit.ClickAsync();
        if (!Target.IsMock)
        {
            await SignInOnHostedPageAsync();
        }

        await Step(5, "Wait for the app");
        await App.ExpectAtAsync(Routes.Annotations);
        await App.WaitForReadyAsync();
        await Expect(App.UserMenu).ToHaveAccessibleNameAsync($"User menu for {name}");
        await ExpectSignedInThroughCallbackAsync(navigations);
    }

    // ACC-SGN-03: A signed-out deep link signs in and returns to the requested page.
    // Signed out, opening the target view's Configurations starts the sign-in with that page as its return path; the
    // sign-in passes /callback (on a deployed target after the AuthKit hosted page) and ends on Configurations.
    [Test]
    [TestCase(13)]
    [NoInputModel("It only signs out, opens Configurations by its address and signs in again.")]
    public async Task SignIn_SignedOutDeepLink_ReturnsToThePage()
    {
        var organizations = new OrganizationsPage(App, Routes);
        await Step(1, "Open the Organizations page and sign out");
        await organizations.OpenAsync();
        var name = await App.SignedInNameAsync();
        await App.SignOutAsync();
        await Expect(new LoginPage(App).ContinueWithAuthKit).ToBeVisibleAsync();

        await Step(2, "Open the target view's Configurations directly");
        var navigations = RecordMainFrameNavigations();
        await App.GotoAsync(Routes.Configurations);
        if (!Target.IsMock)
        {
            await SignInOnHostedPageAsync();
        }

        await Step(3, "Wait for the app");
        await App.ExpectAtAsync(Routes.Configurations);
        await Expect(new ConfigurationsPage(App, Routes).Filter).ToBeVisibleAsync();
        await Expect(App.UserMenu).ToHaveAccessibleNameAsync($"User menu for {name}");
        await ExpectSignedInThroughCallbackAsync(navigations);
    }

    // ACC-SGN-04: The login, callback and unsupported pages handle the return path, sign-in errors and the configured
    // state.
    // Signed in, /login names the user and continues to a same-origin ?returnTo, but to '/' for a protocol-relative one,
    // also for one that only the URL parser makes protocol-relative ("/.//host"); an error of the query shows "Sign-in
    // failed", also one that /callback passes on; /unsupported says the app is configured and opens it. The foreign return
    // paths and the errors come from the JSON model (SignInTests.json).
    [Test]
    [MethodDataSource(nameof(LoginAddresses))]
    [TestCase(19)]
    public async Task SignIn_LoginPage_HandlesReturnPathAndErrors(LoginAddressModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var organizations = new OrganizationsPage(App, Routes);
        await Step(1, "Open the Organizations page and read the user's name");
        await organizations.OpenAsync();
        await Expect(organizations.Heading).ToBeVisibleAsync();
        await Expect(organizations.Organization(Routes.Organization)).ToBeVisibleAsync();
        await Expect(organizations.Project(Routes.Organization, Routes.Project)).ToBeVisibleAsync();
        await Expect(App.UserMenu).ToHaveAccessibleNameAsync(new Regex(@"^User menu for \S"));
        var name = await App.SignedInNameAsync();

        var login = new LoginPage(App);
        await Step(2, "Open the login page with a return path to the organization");
        await login.OpenAsync(Routes.Login(returnTo: $"/{Routes.Organization}"));
        await Expect(login.SignedInText).ToHaveTextAsync($"You are signed in as {name}.");
        await Expect(login.Continue).ToHaveAttributeAsync("href", $"/{Routes.Organization}");
        await Expect(login.ContinueWithAuthKit).ToHaveCountAsync(0);

        await Step(3, "Click \"Continue\"");
        await login.Continue.ClickAsync();
        await App.ExpectAtAsync(Routes.OrganizationOverview);
        await Expect(new OrganizationOverview(App, Routes).Heading).ToBeVisibleAsync();

        await Step(4, "Open the login page with a protocol-relative return path");
        await login.OpenAsync(Routes.Login(returnTo: model.ForeignReturnTo));
        await Expect(login.Continue).ToHaveAttributeAsync("href", "/");

        await Step(5, "Open the login page with a return path that normalizes to a protocol-relative one");
        // The URL parser drops the dot segment, so "/.//evil.example" becomes "//evil.example" (424-420).
        await login.OpenAsync(Routes.Login(returnTo: model.DisguisedReturnTo));
        await Expect(login.Continue).ToHaveAttributeAsync("href", "/");

        await Step(6, "Open the login page with an error description");
        await login.OpenAsync(Routes.Login(errorDescription: model.ErrorDescription));
        await Expect(login.SignInErrorTitle).ToBeVisibleAsync();
        await Expect(login.SignInError).ToHaveTextAsync(model.ErrorDescription);

        await Step(7, "Open the callback with an error");
        await App.GotoAsync(Routes.Callback(error: model.CallbackError));
        await Expect(Page).ToHaveURLAsync(new Regex($@"/login\?(?:[^#]*&)?error={Regex.Escape(model.CallbackError)}(?:[&#]|$)"));
        await Expect(login.SignInErrorTitle).ToBeVisibleAsync();
        await Expect(login.SignInError).ToHaveTextAsync(model.CallbackError);

        await Step(8, "Open the unsupported page");
        var unsupported = new UnsupportedPage(App, Routes);
        await unsupported.OpenAsync();
        await Expect(unsupported.Heading).ToHaveTextAsync(UnsupportedPage.ConfiguredTitle);
        await Expect(unsupported.Description).ToBeVisibleAsync();
        await Expect(unsupported.OpenTheAppLink).ToHaveAttributeAsync("href", "/");

        await Step(9, "Click \"Open the app\"");
        await unsupported.OpenTheAppLink.ClickAsync();
        await App.WaitForReadyAsync();
        await Expect(App.UserMenu).ToHaveAccessibleNameAsync($"User menu for {name}");
    }

    // ACC-SGN-05: The Account page shows the profile and the memberships, and a membership opens its project.
    // The user menu's Account shows the signed-in user's name and e-mail and the account id, which "Copy to clipboard"
    // copies; the target project's membership names its kind and the user's role and opens the project.
    [Test]
    [TestCase(20)]
    [NoInputModel("It only opens the Account page, copies the account id it shows and follows a membership.")]
    public async Task Account_Memberships_OpenTheProject()
    {
        await InstallClipboardRecorderAsync();
        await new OrganizationsPage(App, Routes).OpenAsync();
        var name = await App.SignedInNameAsync();

        await Step(1, "Open the user menu and pick \"Account\"");
        await App.OpenUserMenuAsync();
        await App.UserMenuItem("Account").ClickAsync();
        await App.ExpectAtAsync(Routes.Account);
        var account = new AccountPage(App, Routes);
        await Expect(account.Heading).ToBeVisibleAsync();

        await Step(2, "Look at the profile card");
        await Expect(account.ProfileName).ToHaveTextAsync(name);

        // The mock's pool e-mails are placeholders; the mock user is ada@example.com.
        await Expect(account.ProfileEmail).ToHaveTextAsync(Target.IsMock ? EmailAddress() : new Regex($"^{Regex.Escape(User.Email)}$", RegexOptions.IgnoreCase));
        await Expect(account.AccountId).ToHaveTextAsync(NotBlank());
        await Expect(account.SignOutButton).ToBeVisibleAsync();

        await Step(3, "Click \"Copy to clipboard\"");
        var accountId = await account.AccountIdAsync();
        await account.CopyAccountIdButton.ClickAsync();
        await WaitForCopiedTextAsync(accountId);

        await Step(4, "Look at \"Memberships\"");
        var key = $"{Routes.Organization}.{Routes.Project}";
        var membership = account.Membership(key);
        await Expect(membership).ToHaveAccessibleNameAsync(new Regex($@"^{Regex.Escape(key)} Project (Reader|Contributor|Contributor \+ secrets|Administrator|Owner)$"));

        await Step(5, "Click the project's membership");
        await membership.ClickAsync();
        await App.ExpectAtAsync((Routes with { View = AppRoutes.DefaultView }).Annotations);
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+$")]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"\S")]
    private static partial Regex NotBlank();
}
