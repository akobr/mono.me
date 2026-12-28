namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueSecretTests.KeyValues_HyokValue_EncryptsInBrowser in KeyValueSecretTests.json: the key, its
// first and its second value, the protection level of both (its label), and the recipient the browser encrypts them
// for.
public sealed record KeyValueHyokModel(string Key, string Value, string NewValue, string Level, KeyValueRecipient Recipient);
