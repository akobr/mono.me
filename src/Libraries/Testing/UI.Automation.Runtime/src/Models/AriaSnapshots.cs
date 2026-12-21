using System.Text;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime.Models;

// The ARIA snapshot of a page or a locator for the output model. One reading is three calls to Playwright, the count,
// the values of the password fields below the root and the snapshot, which have 2 s together; the wait ends by the
// session's TimeProvider, and the snapshot gets the time that is left as its own Timeout. A call that is left behind
// has its exception observed. The test's cancellation is not used: it may have ended already. Any exception becomes the
// reading's error, and when the passwords cannot be read no snapshot is taken.
internal static partial class AriaSnapshots
{
    public const string BodyRoot = "body";

    public const string PasswordFields = "input[type=password]";

    public const string PasswordValues = "elements => elements.map(element => element.value)";

    public const int MinimumLength = 4;

    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    // The page's root (Output:AriaRoot), or body when it matches nothing.
    public static Task<Reading> ReadPageAsync(IPage page, string root, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(page);
        return ReadAsync(started => ReadCoreAsync(page.Locator(root), page.Locator(BodyRoot), started, timeProvider), timeProvider);
    }

    // A locator of the test (OutputModel.ObserveAsync); one that matches nothing is an error.
    public static Task<Reading> ReadLocatorAsync(ILocator locator, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return ReadAsync(started => ReadCoreAsync(locator, null, started, timeProvider), timeProvider);
    }

    // The snapshot with each password replaced by *** in the two forms a snapshot writes: its whitespace collapsed to
    // single spaces and trimmed, and the same with \ and " escaped (a quoted line). A value under 4 characters only as
    // the whole text of a text box line, so that ordinary text keeps its short words.
    public static string Mask(string snapshot, IEnumerable<string?> passwords)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(passwords);

        var values = passwords
            .Select(password => password is null ? string.Empty : Whitespace().Replace(password, " ").Trim())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(value => value.Length)
            .ToList();
        foreach (var value in values)
        {
            var quoted = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            snapshot = value.Length >= MinimumLength
                ? snapshot.Replace(quoted, SettingsRedaction.Mask, StringComparison.Ordinal).Replace(value, SettingsRedaction.Mask, StringComparison.Ordinal)
                : MaskTextBoxValue(snapshot, value, quoted);
        }

        return snapshot;
    }

    // The path of a page's URL, percent-decoded, without its query and fragment.
    public static string PathOf(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return Uri.UnescapeDataString(uri.AbsolutePath);
        }

        var end = url.IndexOfAny(['?', '#']);
        return Uri.UnescapeDataString(end < 0 ? url : url[..end]);
    }

    // "TimeoutException: …", one line of at most 200 characters.
    public static string ErrorOf(Exception exception)
    {
        var text = $"{exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" ").Trim();
        return text.Length > 200 ? $"{text[..199]}…" : text;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    private static async Task<Reading> ReadAsync(Func<long, Task<string>> read, TimeProvider timeProvider)
    {
        var started = timeProvider.GetTimestamp();
        Task<string> work;
        try
        {
            work = read(started);
        }
        catch (Exception exception)
        {
            return new Reading(null, ErrorOf(exception));
        }

        try
        {
            return new Reading(await work.WaitAsync(Limit, timeProvider), null);
        }
        catch (TimeoutException) when (!work.IsCompleted)
        {
            // Left behind: its exception, when it comes, is observed.
            _ = work.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new Reading(null, $"TimeoutException: the snapshot took more than {Limit.TotalSeconds:0} s.");
        }
        catch (Exception exception)
        {
            return new Reading(null, ErrorOf(exception));
        }
    }

    // fallback: the locator when root matches nothing; null makes that an error.
    private static async Task<string> ReadCoreAsync(ILocator root, ILocator? fallback, long started, TimeProvider timeProvider)
    {
        var locator = root;
        if (await root.CountAsync() == 0)
        {
            locator = fallback ?? throw new InvalidOperationException("the locator matches no element.");
        }

        locator = locator.First;
        var passwords = await locator.Locator(PasswordFields).EvaluateAllAsync<string?[]>(PasswordValues);
        var left = Limit - timeProvider.GetElapsedTime(started);
        if (left <= TimeSpan.Zero)
        {
            throw new TimeoutException($"the snapshot took more than {Limit.TotalSeconds:0} s.");
        }

        var snapshot = await locator.AriaSnapshotAsync(new LocatorAriaSnapshotOptions { Timeout = (float)Math.Max(1, left.TotalMilliseconds) });
        return Mask(snapshot, passwords ?? []);
    }

    // A text box line whose text is the value: - textbox "Password": abc, or quoted.
    private static string MaskTextBoxValue(string snapshot, string value, string quoted)
    {
        var lines = snapshot.Split('\n');
        var builder = new StringBuilder(snapshot.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var end = line.EndsWith('\r') ? "\r" : string.Empty;
            var text = line[..(line.Length - end.Length)];
            if (text.TrimStart().StartsWith("- textbox", StringComparison.Ordinal))
            {
                foreach (var form in new[] { $": \"{quoted}\"", $": {value}" })
                {
                    if (text.EndsWith(form, StringComparison.Ordinal))
                    {
                        text = $"{text[..^form.Length]}: {SettingsRedaction.Mask}";
                        break;
                    }
                }
            }

            builder.Append(text).Append(end);
            if (index < lines.Length - 1)
            {
                builder.Append('\n');
            }
        }

        return builder.ToString();
    }

    // A snapshot that was read: its text with the passwords masked, or the error of the reading.
    public sealed record Reading(string? Snapshot, string? Error);
}
