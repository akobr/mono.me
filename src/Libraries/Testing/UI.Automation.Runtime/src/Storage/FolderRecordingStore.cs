using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Testing.UI.Automation.Runtime.Storage;

// A recording store in a folder (Recording:Store:Kind Folder, Recording:Store:Folder:Path): a path of the store is a
// file under the folder. A file is created with FileMode.CreateNew, so one that exists is a conflict
// (RecordingStoreConflictException), never an overwrite; a write that fails removes the file it began. The folders are
// created by the first write; a folder that does not exist lists nothing.
public sealed class FolderRecordingStore : IRecordingStore
{
    private readonly IFileSystem fileSystem;

    public FolderRecordingStore(string root, IFileSystem? fileSystem = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        this.fileSystem = fileSystem ?? new FileSystem();
        Root = this.fileSystem.Path.GetFullPath(root);
    }

    public string Kind => RecordingStoreSettings.FolderKind;

    // The absolute path of the folder.
    public string Root { get; }

    public Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPrefix(prefix, nameof(prefix));

        // The folder of the prefix's last '/': "SCH-TYP-06/case-" lists the folder SCH-TYP-06, and its files whose path
        // starts with the prefix.
        var slash = prefix.LastIndexOf(RecordingStorePaths.Separator);
        var directory = slash < 0 ? Root : FullPath(prefix[..slash]);
        if (!fileSystem.Directory.Exists(directory))
        {
            return Task.FromResult<IReadOnlyList<StoredFile>>([]);
        }

        var files = new List<StoredFile>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = fileSystem.Path.GetRelativePath(Root, file).Replace(fileSystem.Path.DirectorySeparatorChar, RecordingStorePaths.Separator);
            if (path.StartsWith(prefix, StringComparison.Ordinal))
            {
                var info = fileSystem.FileInfo.New(file);
                files.Add(new StoredFile(path, info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
            }
        }

        return Task.FromResult<IReadOnlyList<StoredFile>>([.. files.OrderBy(file => file.Path, StringComparer.Ordinal)]);
    }

    public async Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPath(path, nameof(path));
        ArgumentNullException.ThrowIfNull(content);

        var file = FullPath(path);
        fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(file)!);

        FileSystemStream target;
        try
        {
            target = fileSystem.FileStream.New(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (IOException exception) when (fileSystem.File.Exists(file))
        {
            throw new RecordingStoreConflictException(path, exception);
        }

        try
        {
            await using (target)
            {
                await content.CopyToAsync(target, cancellationToken);
            }
        }
        catch
        {
            // The file this write began: a partial file would pass for a stored one.
            TryDelete(file);
            throw;
        }
    }

    public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPath(path, nameof(path));

        var file = FullPath(path);
        if (!fileSystem.File.Exists(file))
        {
            throw new FileNotFoundException($"The recording store has no {path}.", path);
        }

        return Task.FromResult<Stream>(fileSystem.File.OpenRead(file));
    }

    private string FullPath(string path)
    {
        return fileSystem.Path.Combine([Root, .. path.Split(RecordingStorePaths.Separator)]);
    }

    private void TryDelete(string file)
    {
        try
        {
            fileSystem.File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The write's own error is the one that counts.
        }
    }
}
