using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The recording profile as committed, for the tests that need no target.
internal static class RecordingProfile
{
    // The committed testsettings.json and testsettings.recording.json of the test assembly, without the user secrets and
    // the environment.
    public static UiAutomationSettings Load()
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

    // The text as an output model normalizes it after the placeholders: each pattern of the profile (Output:Normalize) in
    // its order (no option of the model's changes these patterns). The patterns alone: OutputModel builds its steps
    // internally, and the order of the redaction, the placeholders, <time> and <guid> before them is the library's test.
    public static string Normalize(string text) => Normalize(text, Load().Output.Normalize);

    // The same with these patterns only.
    public static string Normalize(string text, IEnumerable<OutputNormalizer> normalizers)
    {
        ArgumentNullException.ThrowIfNull(normalizers);

        foreach (var normalizer in normalizers)
        {
            text = Regex.Replace(text, normalizer.Pattern, normalizer.Replacement, RegexOptions.None, TimeSpan.FromSeconds(1));
        }

        return text;
    }
}
