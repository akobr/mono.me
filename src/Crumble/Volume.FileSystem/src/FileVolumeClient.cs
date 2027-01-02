using System.IO.Abstractions;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace _42.Crumble;

/// <summary>The entities of a volume are the files in a folder and below it. The client does not create this folder.</summary>
/// <remarks>
/// Everything that touches a file runs on a thread of the pool, because it can block. And no method goes on in the turn of
/// the grain that calls it (<c>ConfigureAwait(false)</c>). Code that blocks until a method ends can hold this turn, such as
/// the constructor of a crumb, and the two would wait for each other.
/// </remarks>
internal sealed class FileVolumeClient(IFileSystem fileSystem, VolumeFolder folder, VolumePaths paths, JsonSerializerOptions serializerOptions) : IVolumeClient
{
    /// <summary>A listing hands over about this many files at once.</summary>
    private const int BatchSize = 1_000;

    /// <summary>
    /// How often a new content tries to replace a file that is open on Windows. It is a number and not a time, because on a
    /// computer that is busy the time can be over after a few attempts. Together they take two to three seconds.
    /// </summary>
    private const int ReplaceAttempts = 100;

    private static readonly TimeSpan ReplacePause = TimeSpan.FromMilliseconds(20);

    public async Task<Stream?> GetContent(string path, CancellationToken cancellationToken = default)
    {
        var name = paths.GetName(path);
        return await Task.Run(() => Open(name), cancellationToken).ConfigureAwait(false);
    }

    public async Task WriteContent(string path, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = paths.GetName(path);

        if (content is { CanSeek: true, Length: > 0 } && content.Position >= content.Length)
        {
            throw new ArgumentException("The stream is at its end, so nothing would be written. Set its position back to the start.", nameof(content));
        }

        await Task.Run(() => WriteAsync(name, content, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public async Task<TModel?> GetModel<TModel>(string path, CancellationToken cancellationToken = default)
    {
        var content = await GetContent(path, cancellationToken).ConfigureAwait(false);

        if (content is null)
        {
            return default;
        }

        await using (content.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync<TModel>(content, serializerOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException($"The entity '{path}' has the JSON value null, which is not a model.");
        }
    }

    public async Task WriteModel<TModel>(string path, TModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        // in memory first: a model that cannot be serialised must not touch the folder
        using var content = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(model, serializerOptions), writable: false);
        await WriteContent(path, content, cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<string> GetItems(string path, CancellationToken cancellationToken = default)
    {
        var prefix = paths.GetPrefix(path);

        return FileStorage.IsPrefix(prefix)
            ? ListPathsAsync(prefix, cancellationToken)
            : throw new ArgumentException($"The path '{path}' cannot be the start of one in a volume of files. For each of its parts, {FileStorage.NameRule}.", nameof(path));
    }

    private async IAsyncEnumerable<string> ListPathsAsync(string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var listings = folder.Walk([prefix]).GetEnumerator();
        var batch = new List<string>();

        while (await Task.Run(ReadBatch, cancellationToken).ConfigureAwait(false))
        {
            foreach (var name in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return paths.GetPath(name);
            }
        }

        bool ReadBatch()
        {
            batch.Clear();

            while (batch.Count < BatchSize && listings.MoveNext())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var listing = listings.Current;
                CheckListing(listing);
                batch.AddRange(listing.Files.Select(file => listing.Path + file.Name));
            }

            return batch.Count > 0;
        }
    }

    /// <summary>
    /// A listing that leaves something out must not look like a complete one. Only a folder that the application may not
    /// read is left out, and one that somebody has deleted.
    /// </summary>
    private void CheckListing(FolderListing listing)
    {
        if (listing.Problem is null)
        {
            return;
        }

        // the files before this folder were listed long ago when the caller works on each, so the whole disk can be away now
        folder.CheckContent();

        if (listing.Problem is IOException problem && !listing.IsGone)
        {
            throw new IOException($"The folder '{listing.Path}' of the volume cannot be read: {problem.Message}", problem);
        }
    }

    private Stream? Open(string name)
    {
        try
        {
            return folder.Open(folder.GetFile(name));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or PathTooLongException)
        {
            // without the whole volume it would be wrong to say that the file is missing
            folder.Check();
            return null;
        }
    }

    /// <summary>Writes next to the file and replaces it at the end, so that nobody reads half of the content.</summary>
    private async Task WriteAsync(string name, Stream content, CancellationToken cancellationToken)
    {
        var file = folder.GetFile(name);
        folder.Check();

        if (fileSystem.Directory.Exists(file.FullName))
        {
            throw new IOException($"The entity '{name}' cannot be written, because there is a folder with this name.");
        }

        fileSystem.Directory.CreateDirectory(file.DirectoryName!);
        var partial = fileSystem.Path.Join(file.DirectoryName, FileStorage.CreatePartialName());

        try
        {
            await using (var stream = fileSystem.FileStream.New(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                await content.CopyToAsync(stream, cancellationToken);

                // or a computer that loses its power can have the new name on its disk and not the content
                stream.Flush(flushToDisk: true);
            }

            await ReplaceAsync(partial, file, name, cancellationToken);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    /// <summary>Windows does not replace a file while somebody has it open, and most readers are short.</summary>
    private async Task ReplaceAsync(string partial, IFileInfo file, string name, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                fileSystem.File.Move(partial, file.FullName, overwrite: true);
                return;
            }
            catch (Exception exception) when (OperatingSystem.IsWindows() && IsMaybeOpen(exception, file))
            {
                if (attempt == ReplaceAttempts && !file.Exists)
                {
                    throw;
                }

                if (attempt == ReplaceAttempts)
                {
                    throw new IOException($"The entity '{name}' cannot be replaced, because the file is open or the application has no right to delete it. A crumb that has read it must close its stream first.", exception);
                }
            }

            await Task.Delay(ReplacePause, cancellationToken);
        }
    }

    /// <summary>
    /// The same exception also stands for a file that may not be written, which waiting does not change. A file that is not
    /// there any more was open in this moment, by somebody who has deleted it.
    /// </summary>
    private static bool IsMaybeOpen(Exception exception, IFileInfo file)
    {
        const int SharingViolation = unchecked((int)0x80070020);

        file.Refresh();
        return exception.HResult == SharingViolation || (exception is UnauthorizedAccessException && (!file.Exists || !file.Attributes.HasFlag(FileAttributes.ReadOnly)));
    }

    private void TryDelete(string partial)
    {
        try
        {
            fileSystem.File.Delete(partial);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // the first exception is the one that says what went wrong, and no listing shows this file
        }
    }
}
