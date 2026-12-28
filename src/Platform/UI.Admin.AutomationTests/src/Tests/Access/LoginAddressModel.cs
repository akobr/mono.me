namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of SignInTests.SignIn_LoginPage_HandlesReturnPathAndErrors in SignInTests.json, what the addresses of the
// sign-in pages carry: two values of ?returnTo of /login, a protocol-relative one and one that only the URL parser makes
// protocol-relative, the ?error_description of /login, and the ?error of /callback.
public sealed record LoginAddressModel(string ForeignReturnTo, string DisguisedReturnTo, string ErrorDescription, string CallbackError);
