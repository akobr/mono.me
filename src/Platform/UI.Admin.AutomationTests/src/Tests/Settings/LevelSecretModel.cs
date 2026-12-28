using _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of the two tests of a protection level that a stored secret uses. SecretKeys_RotateStandardKey_ShowsNewVersion of
// SettingsKeysRecipientsTests (SettingsKeysRecipientsTests.json) rotates the key of the level, and
// SecretsPolicy_DisableLevelInUse_ShowsCountsPerView of SettingsSecretsPolicyTests (SettingsSecretsPolicyTests.json) turns
// the level off. The test creates the secret without picking a level, so Level is the default one of a new project,
// Standard.
public sealed record LevelSecretModel(string Level, KeyValueEntry Secret);
