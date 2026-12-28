namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSecretsPolicyTests.SecretsPolicy_AllowByokUnverified_IsRefused in SettingsSecretsPolicyTests.json: the
// level that the test tries to allow, by its label in the admin UI, and the customer key that it needs, saved and never
// verified: the versionless URI of a key in a vault that does not exist, and a tenant id. The test expects
// what BYOK needs ("A verified customer key") and its refusal, so another level is another test.
public sealed record CustomerKeyModel(string Level, string KeyUri, string TenantId);
