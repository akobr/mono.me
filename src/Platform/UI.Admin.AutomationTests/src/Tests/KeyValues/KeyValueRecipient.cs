namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// A HYOK recipient of a project, in the model of a test: its id, its name and its public key (PEM or JWK).
public sealed record KeyValueRecipient(string Id, string Name, string PublicKey);
