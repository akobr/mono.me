namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSecretsPolicyTests.SecretsPolicy_AllowHyok_ProtectsLastRecipient in SettingsSecretsPolicyTests.json:
// the level that the test allows and makes the default, by its label in the admin UI, and the only recipient, which the
// level needs. The test expects what HYOK needs and its refusals, so another level is another test.
public sealed record HyokRecipientModel(string Level, RecipientEntry Recipient);
