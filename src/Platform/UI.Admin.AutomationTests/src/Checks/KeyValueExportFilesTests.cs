using System.Text;
using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The checks of an exported file (KeyValueExportFiles): an export that leaves a secret out has no sign of it, a key
// without a value included, and an error never holds a value, which may be a secret. Plain TUnit tests, no target.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class KeyValueExportFilesTests
{
    private const string Key = "db.password";
    private const string EnvKey = "DB__PASSWORD";
    private const string Value = "sample-value-0123456789";
    private const string OtherValue = "another-value-0123456789";

    [Test]
    public async Task AFlatValue_IsTheOneOfTheKey()
    {
        KeyValueExportFiles.ExpectFlatValue(new JsonObject { [Key] = Value }, Key, Value);

        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectFlatValue(new JsonObject { [Key] = OtherValue }, Key, Value), "The flat JSON has another value for 'db.password'.");
        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectFlatValue(new JsonObject { [Key] = null }, Key, Value), "The flat JSON has no value for 'db.password'.");
        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectFlatValue(new JsonObject(), Key, Value), "The flat JSON has no key 'db.password'.");
    }

    // An app that wrote "db.password": null for a secret would still tell that the key exists.
    [Test]
    [Arguments(null)]
    [Arguments(Value)]
    public async Task AFlatKeyThatIsLeftOut_IsNotInTheFile_AlsoNotWithoutAValue(string? value)
    {
        KeyValueExportFiles.ExpectFlatValue(new JsonObject { ["db.host"] = "localhost" }, Key, null);

        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectFlatValue(new JsonObject { [Key] = value }, Key, null), "The flat JSON has the key 'db.password', which it should leave out.");
    }

    [Test]
    public async Task AnEnvLine_IsTheOneOfTheKey()
    {
        KeyValueExportFiles.ExpectEnvLine(Env($"DB__HOST=localhost\r\n{EnvKey}={Value}"), EnvKey, Value);

        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectEnvLine(Env($"{EnvKey}={OtherValue}"), EnvKey, Value), "acme.env has another value in the line of DB__PASSWORD.");
        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectEnvLine(Env($"{EnvKey}_OLD={Value}"), EnvKey, Value), "acme.env has no line of DB__PASSWORD.");
    }

    [Test]
    [Arguments(null, Value, "has no value")]
    [Arguments(Value, null, "has a value, which it should leave out")]
    [Arguments(OtherValue, Value, "has another value")]
    public async Task AnItemWithAnotherValue_FailsWithoutTheValue(string? actual, string? expected, string reason)
    {
        var item = new JsonObject { ["Key"] = Key, ["Protection"] = "Standard", ["Value"] = actual };

        KeyValueExportFiles.ExpectItem([item], Key, "Standard", actual);

        await ExpectFailureAsync(() => KeyValueExportFiles.ExpectItem([item], Key, "Standard", expected), $"The item 'db.password' of the key/value document {reason}.");
    }

    private static DownloadedFile Env(string text)
    {
        return new DownloadedFile("acme.env", Encoding.UTF8.GetBytes(text));
    }

    private static async Task ExpectFailureAsync(Action check, string message)
    {
        await Assert.That(check).Throws<InvalidOperationException>().WithMessage(message);
    }
}
