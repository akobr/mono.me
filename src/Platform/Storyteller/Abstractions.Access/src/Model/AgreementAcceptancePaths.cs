namespace _42.Platform.Storyteller;

// How an account accepted the agreements (AgreementAcceptance.Path). Stored, so the values never change.
public static class AgreementAcceptancePaths
{
    // POST v1/access/account, with or without an organization: the value names the route.
    public const string Organization = "Organization";

    // The join of the exhibition that created the account.
    public const string Exhibition = "Exhibition";

    // The one-time question of the admin UI, for an account that exists.
    public const string SignIn = "SignIn";

    // A private person who becomes a business customer (POST v1/access/account/agreements with SignedUpAs Business).
    public const string SwitchToBusiness = "SwitchToBusiness";
}
