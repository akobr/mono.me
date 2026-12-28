namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueCreateTests.KeyValues_NewSecretReference_ShowsReferenceBadge in KeyValueCreateTests.json: the
// key, the content type picked for it (its label in the dialog), a value that is no Key Vault reference, and the
// reference the key is created with.
public sealed record KeyValueReferenceModel(string Key, string ContentType, string NoReference, string Reference);
