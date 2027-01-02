using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace _42.Crumble;

/// <summary>The files that a sweep has seen, by their folder: two numbers for each, and not its name.</summary>
/// <remarks>
/// The numbers are the start of a SHA-256, so they are the same in each version of .NET, and nobody can find a name that looks
/// like the one of another known file. With 64 bits somebody can make two names of their own that look the same, after some
/// billion tries. Then the second file counts as a change of the first one, which harms only their own files.
/// </remarks>
internal sealed class KnownFiles
{
    private readonly Dictionary<string, Dictionary<ulong, ulong>> _folders = new(StringComparer.Ordinal);

    /// <param name="block">What <see cref="ToBlock"/> has returned, or <see langword="null"/> for no files.</param>
    public KnownFiles(byte[]? block = null)
    {
        if (block is null)
        {
            return;
        }

        using var reader = new BinaryReader(new MemoryStream(block, writable: false), Encoding.UTF8);

        while (reader.BaseStream.Position < block.Length)
        {
            var folder = reader.ReadString();
            var count = reader.ReadInt32();
            var files = new Dictionary<ulong, ulong>(count);

            for (; count > 0; count--)
            {
                files.Add(reader.ReadUInt64(), reader.ReadUInt64());
            }

            _folders.Add(folder, files);
        }
    }

    public IReadOnlyCollection<string> Folders => _folders.Keys;

    public int Count => _folders.Values.Sum(static files => files.Count);

    public static ulong GetName(string name) => GetStart(Encoding.UTF8.GetBytes(name));

    /// <summary>Gets a number for the time of the last write and the length together.</summary>
    public static ulong GetStamp(DateTime lastWriteTimeUtc, long length)
    {
        Span<byte> values = stackalloc byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(values, lastWriteTimeUtc.Ticks);
        BinaryPrimitives.WriteInt64LittleEndian(values[8..], length);
        return GetStart(values);
    }

    public ulong? Find(string folder, ulong name)
    {
        return _folders.TryGetValue(folder, out var files) && files.TryGetValue(name, out var stamp) ? stamp : null;
    }

    public void Set(string folder, ulong name, ulong stamp)
    {
        if (!_folders.TryGetValue(folder, out var files))
        {
            _folders[folder] = files = [];
        }

        files[name] = stamp;
    }

    /// <summary>Forgets all files of a folder but these.</summary>
    /// <returns>Whether there was one to forget.</returns>
    public bool Keep(string folder, IReadOnlySet<ulong> names)
    {
        if (!_folders.TryGetValue(folder, out var files))
        {
            return false;
        }

        var count = files.Count;

        foreach (var name in files.Keys.Where(name => !names.Contains(name)).ToArray())
        {
            files.Remove(name);
        }

        if (files.Count == 0)
        {
            _folders.Remove(folder);
        }

        return files.Count < count;
    }

    public byte[] ToBlock()
    {
        var block = new MemoryStream();
        using var writer = new BinaryWriter(block, Encoding.UTF8);

        foreach (var (folder, files) in _folders)
        {
            writer.Write(folder);
            writer.Write(files.Count);

            foreach (var (name, stamp) in files)
            {
                writer.Write(name);
                writer.Write(stamp);
            }
        }

        writer.Flush();
        return block.ToArray();
    }

    private static ulong GetStart(ReadOnlySpan<byte> value)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(value, hash);
        return BinaryPrimitives.ReadUInt64LittleEndian(hash);
    }
}
