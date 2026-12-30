namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueRoleTests.KeyValues_Contributor_CreatesPublicKeysOnly in KeyValueRoleTests.json: the public key
// that a Contributor creates, its value and the value saved over it, and the .env line of an import that the test
// cancels, whose key a role with secret rights could mark as a secret (it matches *password*).
public sealed record KeyValueContributorModel(string Key, string Value, string NewValue, string PasswordLine)
{
    public string NewValue { get; } = ModelValue.Require(NewValue, NewValue != Value, "must differ from value");

    public string PasswordLine { get; } = ModelValue.Require(
        PasswordLine,
        PasswordLine.Split('=')[0].Contains("PASSWORD", StringComparison.OrdinalIgnoreCase),
        "must have a key that names a password, which a role with secret rights could mark as a secret");
}
