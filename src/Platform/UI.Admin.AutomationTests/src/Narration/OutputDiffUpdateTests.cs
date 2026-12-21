using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Data;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// What the output models of the suite's recordings hide, without a target: the patterns of the recording profile
// (Output:Normalize of testsettings.recording.json, over the committed files) on the RSA keys that tests generate, and
// the names PlatformData gives what it generates.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class OutputDiffUpdateTests
{
    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideAGeneratedPemKey()
    {
        var pem = PlatformData.RsaPublicKeyPem();

        var normalized = Normalize($"- textbox \"Public key\": {pem}\n- button \"Save\"");

        await Assert.That(normalized).IsEqualTo("- textbox \"Public key\": <public-key>\n- button \"Save\"");
    }

    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideTheNumbersOfAGeneratedJwk()
    {
        var data = new PlatformData(new SeededData(7, nameof(OutputDiffUpdateTests)), "20261222-101500-abcd");

        var jwk = Normalize(PlatformData.RsaPublicJwk());
        var jwks = Normalize(data.PublicRsaJwks());

        await Assert.That(jwk).IsEqualTo("""{"kty":"RSA","n":"<key>","e":"AQAB"}""");
        await Assert.That(jwks).Contains("\"n\":\"<key>\",\"e\":\"AQAB\"");
        await Assert.That(Regex.IsMatch(jwks, "[A-Za-z0-9_-]{300,}")).IsFalse();
    }

    [Test]
    public async Task PlatformData_NamesEachKindItGenerates_InTheOrderOfTheCalls()
    {
        var placeholders = new PlaceholderMap();
        var data = new PlatformData(new SeededData(7, nameof(OutputDiffUpdateTests)), "20261222-101500-abcd", "example.test", placeholders);

        var responsibility = data.AnnotationKey(PlatformData.Responsibility);
        string[] names = [data.OrganizationKey(), data.ProjectKey(), data.ViewName(), data.MachineName(), data.AnnotationPart(), data.KeyValueKey(), data.LabelName(), data.RecipientId(), data.Email()];
        var title = data.Title();

        await Assert.That(string.Join(' ', placeholders.Values.Keys))
            .IsEqualTo("<part-1> <rst-1> <org-1> <prj-1> <view-1> <mach-1> <part-2> <kv-1> <label-1> <recipient-1> <email-1>");
        await Assert.That(string.Join(' ', placeholders.Values.Values))
            .IsEqualTo(string.Join(' ', [responsibility.Split('.')[1], responsibility, .. names]));
        await Assert.That(placeholders.Values.Values).DoesNotContain(title);
    }

    // The text as an output model normalizes it after the placeholders: each pattern of the recording profile in its
    // order (no option of the model's changes these patterns).
    private static string Normalize(string text)
    {
        foreach (var normalizer in RecordingSettings().Output.Normalize)
        {
            text = Regex.Replace(text, normalizer.Pattern, normalizer.Replacement, RegexOptions.None, TimeSpan.FromSeconds(1));
        }

        return text;
    }

    // The committed testsettings.json and testsettings.recording.json of the test assembly, without the user secrets and
    // the environment.
    private static UiAutomationSettings RecordingSettings()
    {
        IFileSystem disk = new FileSystem();
        var files = new MockFileSystem();
        var directory = MockUnixSupport.Path(@"C:\suite\bin");
        foreach (var name in new[] { "testsettings.json", "testsettings.recording.json" })
        {
            files.AddFile(files.Path.Combine(directory, name), new MockFileData(disk.File.ReadAllText(disk.Path.Combine(AppContext.BaseDirectory, name))));
        }

        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = directory,
            FileSystem = files,
            Profile = ToolSettings.DefaultProfile,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });
    }
}
