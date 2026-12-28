namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueVersionTests.KeyValues_SecretVersions_RevealAndCompare in KeyValueVersionTests.json: the key of
// a secret, the values of its two versions, and their protection level (the level's label).
public sealed record KeyValueSecretChangeModel(string Key, string Value, string NewValue, string Level);
