namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// A HYOK recipient in the model of a test: its name, its id, and the size in bits of the RSA key that the test generates for
// it, at least 3072. The settings show the size; the mock shows 3072 for every PEM, so another size fits a deployed target
// only.
public sealed record RecipientEntry(string Name, string Id, int KeyBits)
{
    public int KeyBits { get; } = ModelValue.Require(KeyBits, KeyBits >= 3072, "must be at least 3072, or the recipient is refused");
}
