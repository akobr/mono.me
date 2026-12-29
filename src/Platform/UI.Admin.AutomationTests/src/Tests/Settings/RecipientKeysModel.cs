namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsKeysRecipientsTests.Recipients_AddDisableRemove_RefusesInvalidKeys in
// SettingsKeysRecipientsTests.json: the recipient that the test adds, disables, enables and removes; a text that is no key;
// and the size in bits of a generated RSA key below the 3072 bits a recipient needs. The text and the short key are refused
// before the recipient's own key.
public sealed record RecipientKeysModel(RecipientEntry Recipient, string InvalidKey, int ShortKeyBits)
{
    public int ShortKeyBits { get; } = ModelValue.Require(ShortKeyBits, ShortKeyBits < 3072, "must be less than the 3072 that a recipient needs");
}
