namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of the tests with a public pair beside a secret:
// KeyValueListTests.KeyValues_SearchAndLevelFilter_NarrowTheList and KeyValues_RowMenu_CopiesAndOpens,
// KeyValueSecretTests.KeyValues_BulkChangeProtection_KeepsFailedSelected, and
// KeyValueImportExportTests.KeyValues_ExportWithoutSecrets_LeavesSecretsOut and
// KeyValues_ExportWithSecrets_IncludesValues. The public pair, the secret, and the secret's protection level (the
// level's label).
public sealed record KeyValuePublicAndSecretModel(KeyValueEntry Public, KeyValueEntry Secret, string Level);
