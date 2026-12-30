using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The Settings section's members of the shell: what the browser keeps (localStorage: the Preferences, which apply
// without a Save and without a toast) and the type colors of the document, which follow the saved project settings and
// the Preferences, not the unsaved draft of Settings.
public sealed partial class App
{
    // Waits until the JSON that localStorage keeps under the key has the text value at the path ("types", "exe",
    // "label"), or none for null, up to Execution:ActionTimeoutMs; the error shows what is stored.
    public async Task ExpectStoredSettingAsync(string key, IReadOnlyList<string> path, string? expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(path);

        var kept = expected is null ? "nothing" : $"\"{expected}\"";
        await VerifyAsync($"the browser keeps {kept} as {string.Join('.', path)} of {key}", () => WaitForStoredSettingAsync(key, path, expected));
    }

    // Waits until the CSS variable --st-<code> of the document (the color of an annotation type, e.g. exe) is the
    // color ("#b91c1c").
    public async Task ExpectTypeColorAsync(string code, string color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(color);

        if (!TypeCode().IsMatch(code))
        {
            throw new ArgumentException($"'{code}' is not a type code.", nameof(code));
        }

        await Expect(Page.Locator("html")).ToHaveCSSAsync($"--st-{code}", color);
    }

    [GeneratedRegex("^[a-z]{3}$")]
    private static partial Regex TypeCode();

    private async Task WaitForStoredSettingAsync(string key, IReadOnlyList<string> path, string? expected)
    {
        try
        {
            await Page.WaitForFunctionAsync(
                """
                ([key, path, expected]) => {
                  let value;
                  try {
                    value = JSON.parse(localStorage.getItem(key) ?? 'null');
                  } catch {
                    return false;
                  }
                  for (const part of path) value = value?.[part];
                  return (value ?? null) === expected;
                }
                """,
                new object?[] { key, path.ToArray(), expected },
                new() { PollingInterval = 100 });
        }
        catch (TimeoutException exception)
        {
            var stored = await Page.EvaluateAsync<string?>("key => localStorage.getItem(key)", key);
            var what = expected is null ? "no value" : $"'{expected}'";
            throw new TimeoutException($"localStorage '{key}' did not get {what} at {string.Join('.', path)}; it holds {stored ?? "nothing"}.", exception);
        }
    }
}
