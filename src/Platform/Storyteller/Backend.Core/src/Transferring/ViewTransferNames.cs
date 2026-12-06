namespace _42.Platform.Storyteller.Transferring;

public static class ViewTransferNames
{
    // The storage queue of the jobs and the blob container of their archives. They keep their first names: jobs
    // live a day, and renaming deployed resources gains nothing.
    public const string Queue = "configuration-transfers";
    public const string Container = "configuration-transfers";

    // Where the Functions runtime moves a message after its last failed delivery (maxDequeueCount of host.json).
    public const string PoisonQueue = Queue + "-poison";

    public static string GetArchiveName(ViewTransferMessage message)
    {
        return GetArchiveName(message.Organization, message.Project, message.View, message.Kind, message.Id);
    }

    public static string GetArchiveName(string organization, string project, string view, ViewTransferKind kind, string id)
    {
        var folder = kind == ViewTransferKind.Export ? "exports" : "imports";
        return $"{organization}/{project}/{view}/{folder}/{id}.zip";
    }

    // The folder of every archive of an organization, of a project (with a project) or of a view (with both), for the
    // purge's IViewArchiveStorage.DeleteByPrefixAsync. It ends with '/', so a project never matches a longer name.
    public static string GetArchivePrefix(string organization, string? project = null, string? view = null)
    {
        if (view is not null && project is null)
        {
            throw new ArgumentException("A view's prefix needs its project.", nameof(project));
        }

        return project is null
            ? $"{organization}/"
            : view is null
                ? $"{organization}/{project}/"
                : $"{organization}/{project}/{view}/";
    }

    // A prefix of DeleteByPrefixAsync must name a whole folder: not empty, and ending with '/'.
    public static void EnsureArchivePrefix(string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || prefix[0] == '/' || !prefix.EndsWith('/'))
        {
            throw new ArgumentException($"The archive prefix '{prefix}' must name a folder: not empty, and ending with '/'.", nameof(prefix));
        }
    }
}
