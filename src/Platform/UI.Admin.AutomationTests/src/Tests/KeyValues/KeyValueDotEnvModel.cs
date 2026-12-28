namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueImportExportTests.KeyValues_ImportDotEnv_MarksPasswordAsSecret in
// KeyValueImportExportTests.json: the two .env lines of the import, the host's and the password's, and the protection
// level that Mark keys matching gives the password (the level's label).
public sealed record KeyValueDotEnvModel(string HostLine, string PasswordLine, string Level);
