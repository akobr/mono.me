using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;
using DeletionStatus = _42.Platform.Storyteller.DeletionStatus;

namespace _42.Platform.Cli.Output;

// What the delete, purge and restore of an organization, a project or a view print (spec 424-390, 18): the preview, the
// typed confirmation, the deletion with its restore hint, and the wait for the purge (--wait).
public static class DeletionConsoleExtensions
{
    // The preview of a delete: for an organization every project in it, members or not, then what the delete removes.
    public static void WriteDeletionPreview(this IExtendedConsole console, string subject, DeletionPreview preview, ProjectDisplay? display = null)
    {
        console.WriteHeader($"Delete {subject}");

        if (preview.Kind == DeletionPreviewKind.Organization)
        {
            var projects = preview.Projects?.OrderBy(project => project, StringComparer.Ordinal).ToList() ?? [];

            if (projects.Count == 0)
            {
                console.WriteLine("The organization has no project.");
            }
            else
            {
                console.WriteLine($"Every project of the organization is deleted with it ({projects.Count}):");

                foreach (var project in projects)
                {
                    console.WriteLine($"  - {project}");
                }
            }
        }

        var counts = new List<(string Label, int Count)>();

        if (preview.Kind != DeletionPreviewKind.View)
        {
            counts.Add(("Views", preview.Views));
        }

        counts.Add(("Annotations", preview.Annotations));
        counts.Add(("Configurations", preview.Configurations));
        counts.Add(("Public pairs", preview.KeyValues));
        counts.Add(("Secrets", preview.Secrets));

        if (preview.Kind != DeletionPreviewKind.View)
        {
            counts.Add(("Machines", preview.Machines));
            counts.Add(("Members", preview.Members));
            counts.Add(("Pending invitations", preview.Invitations));
        }

        var width = counts.Max(count => count.Label.Length);
        console.WriteLine("It removes:");

        foreach (var (label, count) in counts)
        {
            console.WriteLine($"  {label.PadRight(width)}  {count.ToString(CultureInfo.InvariantCulture)}");
        }

        console.WriteLine($"Counted at {AuditConsoleExtensions.FormatTime(preview.CountedAt, display)}.".ThemedLowlight(console.Theme));
    }

    // The name typed again, as the key/value deletes ask for it: trimmed and in any case.
    public static bool ConfirmByTyping(this IExtendedConsole console, string expected, string message)
    {
        var typed = console.Input<string>(message);
        return string.Equals(typed?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    // "Deleted the project 'acme.web'.", then when its purge starts and how to restore it until then.
    public static void WriteDeleted(this IExtendedConsole console, DeletionReceipt deletion, ProjectDisplay? display = null)
    {
        var projects = deletion.Projects.Count switch
        {
            0 => string.Empty,
            1 => " with its 1 project",
            _ => $" with its {deletion.Projects.Count.ToString(CultureInfo.InvariantCulture)} projects",
        };

        console.WriteLine($"Deleted {deletion.Subject}{projects}.");
        console.WriteRestoreHint(deletion, display);
    }

    public static void WriteRestoreHint(this IExtendedConsole console, DeletionReceipt deletion, ProjectDisplay? display = null)
    {
        console.WriteLine($"It is purged after {AuditConsoleExtensions.FormatTime(deletion.PurgeAfter, display)}; until then restore it with '{deletion.RestoreCommand}'.");
    }

    // The answer of a purge request: a repeated request, or one after the purge started, answers the deletion as it is.
    public static void WritePurgeRequested(this IExtendedConsole console, DeletionReceipt deletion)
    {
        console.WriteLine(deletion.Status switch
        {
            DeletionStatus.Pending => $"The purge of {deletion.Subject} starts within a few minutes; once it starts, it can no longer be restored.",
            DeletionStatus.Purging => $"The purge of {deletion.Subject} has started.",
            DeletionStatus.Failed => $"The purge of {deletion.Subject} failed before; it is tried again within a few minutes.",
            DeletionStatus.Purged => $"{Capitalize(deletion.Subject)} is purged already.",
            _ => $"{Capitalize(deletion.Subject)} was restored; nothing is purged.",
        });
    }

    // --wait: reads the deletion until its purge ends (Purged), fails (Failed) or is undone (Restored), or the timeout
    // runs out. Without a purge request, a purge that starts after the timeout is not waited for.
    public static async Task<int> WaitForPurgeAsync(
        this IExtendedConsole console,
        JobPolling polling,
        Func<Task<DeletionReceipt>> read,
        DeletionReceipt current,
        TimeSpan timeout,
        DateTimeOffset now,
        ProjectDisplay? display = null)
    {
        if (current is { Status: DeletionStatus.Pending, PurgeRequestedAt: null } && current.PurgeAfter > now + timeout)
        {
            console.WriteLine($"sform does not wait: the purge of {current.Subject} starts after {AuditConsoleExtensions.FormatTime(current.PurgeAfter, display)}, later than --timeout allows; --purge-now starts it at once.");
            return ExitCodes.WARNING_ABORTED;
        }

        console.WriteLine($"Waiting for the purge of {current.Subject}…".ThemedLowlight(console.Theme));
        var last = Progress(current);
        DeletionReceipt finished;
        bool isDone;

        try
        {
            (finished, isDone) = await polling.WaitAsync(
                read,
                deletion => deletion.Status is DeletionStatus.Purged or DeletionStatus.Failed or DeletionStatus.Restored,
                timeout,
                deletion =>
                {
                    var progress = Progress(deletion);

                    if (!string.Equals(progress, last, StringComparison.Ordinal))
                    {
                        console.WriteLine($"  {progress}".ThemedLowlight(console.Theme));
                        last = progress;
                    }
                });
        }
        catch (ApiException exception) when (exception.StatusCode == 404 && !exception.IsDeletedTarget())
        {
            // The deletion of a purged target stays readable for the one who deleted it or asked for its purge; for
            // another Owner it is gone with the target.
            console.WriteLine($"{Capitalize(current.Subject)} is purged; its deletion can no longer be read.");
            return ExitCodes.SUCCESS;
        }

        if (!isDone)
        {
            console.WriteLine($"The purge of {finished.Subject} is still {Describe(finished.Status)}; it continues on the server.");
            return ExitCodes.WARNING_ABORTED;
        }

        switch (finished.Status)
        {
            case DeletionStatus.Restored:
                console.WriteLine($"{Capitalize(finished.Subject)} was restored meanwhile; nothing was purged.");
                return ExitCodes.WARNING_ABORTED;

            case DeletionStatus.Failed:
                var error = finished.Progress?.LastError is { Length: > 0 } lastError ? $": {lastError}" : ".";
                var retry = finished.Progress?.NextAttemptAt is { } next
                    ? $" It is tried again after {AuditConsoleExtensions.FormatTime(next, display)}."
                    : string.Empty;
                console.WriteLine($"The purge of {finished.Subject} failed{error}{retry}".ThemedError(console.Theme));
                return ExitCodes.ERROR_SERVICE_FAILURE;

            default:
                console.WriteLine($"{Capitalize(finished.Subject)} is purged.");

                if (DescribeReport(finished.Report) is { } report)
                {
                    console.WriteLine($"Removed {report}.".ThemedLowlight(console.Theme));
                }

                return ExitCodes.SUCCESS;
        }
    }

    // The status in words: "pending", "purging", "purged", "restored", "failed".
    public static string Describe(DeletionStatus status)
    {
        return status.ToString().ToLowerInvariant();
    }

    // A subject at the start of a sentence: "The project 'acme.web'".
    public static string Capitalize(string text)
    {
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    // "2 projects, 3 machines, 120 items, 2 keys": the counts of a purge that are not zero.
    internal static string? DescribeReport(DeletionReport? report)
    {
        if (report is null)
        {
            return null;
        }

        var parts = new List<string>();
        Add(parts, report.Projects, "project", "projects");
        Add(parts, report.Machines, "machine", "machines");
        Add(parts, report.Credentials, "credential", "credentials");
        Add(parts, report.Items?.Values.Sum() ?? 0, "item", "items");
        Add(parts, report.Keys, "key", "keys");
        Add(parts, report.Archives, "archive", "archives");
        Add(parts, report.Invitations, "invitation", "invitations");
        Add(parts, report.Accounts, "membership", "memberships");
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static void Add(List<string> parts, int count, string one, string many)
    {
        if (count > 0)
        {
            parts.Add($"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}");
        }
    }

    // "purging: Data", or the status alone.
    private static string Progress(DeletionReceipt deletion)
    {
        return deletion is { Status: DeletionStatus.Purging, Progress.Stage: var stage }
            ? $"{Describe(deletion.Status)}: {stage}"
            : Describe(deletion.Status);
    }
}
