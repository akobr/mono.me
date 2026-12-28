namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsKeysRecipientsTests.SecretKeys_AllowHsm_CreatesAndRotatesHsmKey in SettingsKeysRecipientsTests.json:
// the protection level that the test allows, by its label in the admin UI, and whose key it then rotates. The
// test expects what HSM needs and shows, so another level is another test.
public sealed record AllowedLevelModel(string Level);
