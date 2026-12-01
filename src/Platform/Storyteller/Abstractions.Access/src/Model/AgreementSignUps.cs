namespace _42.Platform.Storyteller;

// The capacity in which an account accepted the agreements (AgreementAcceptance.SignedUpAs). Stored, so the values never
// change. Strings, not an enum, like the path: an older API still reads the account.
public static class AgreementSignUps
{
    // A business customer: a company, a sole trader, or a person who acts for their employer. Accepts the Customer
    // License Agreement and the Data Processing Agreement.
    public const string Business = "Business";

    // A private person who uses the platform mainly outside their trade, business or profession (CLA 1). Accepts the
    // Customer License Agreement only; the privacy policy covers their personal data.
    public const string Consumer = "Consumer";
}
