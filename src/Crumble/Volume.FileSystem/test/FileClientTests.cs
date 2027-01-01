using System.IO.Abstractions;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.FileSystem;

/// <summary>What a client of a volume does on each file system. The unit tests run it on the mock, the integration tests on a real one.</summary>
public abstract class FileClientTests
{
    private ServiceProvider? _services;

    /// <summary>Gets the full path of the volume, which is there and empty.</summary>
    protected abstract string Folder { get; }

    protected abstract IFileSystem FileSystem { get; }

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private protected IVolumeClient Client => CreateClient();

    [Fact]
    public async Task Content_comes_back_as_it_was_written()
    {
        await WriteAsync("in/2026/a b.txt", "first");
        await WriteAsync("in/2026/a b.txt", "2nd");

        (await ReadAsync("in/2026/a b.txt")).ShouldBe("2nd");
        FileSystem.File.ReadAllText(PathOf("in/2026/a b.txt")).ShouldBe("2nd");
        GetNames("in/2026").ShouldBe(["a b.txt"]);
    }

    [Fact]
    public async Task Content_is_written_from_the_position_of_the_stream()
    {
        using var content = new MemoryStream("skipped written"u8.ToArray());
        content.Position = 8;

        await Client.WriteContent("a.txt", content, Cancellation);

        (await ReadAsync("a.txt")).ShouldBe("written");
    }

    [Fact]
    public async Task A_stream_at_its_end_is_refused_and_an_empty_one_is_written()
    {
        using var atItsEnd = new MemoryStream("text"u8.ToArray());
        atItsEnd.Position = 4;

        await Should.ThrowAsync<ArgumentException>(() => Client.WriteContent("a.txt", atItsEnd, Cancellation));
        await Should.ThrowAsync<ArgumentNullException>(() => Client.WriteContent("a.txt", null!, Cancellation));
        (await Client.GetContent("a.txt", Cancellation)).ShouldBeNull();

        await WriteAsync("a.txt", string.Empty);
        (await ReadAsync("a.txt")).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task The_stream_of_a_file_can_seek()
    {
        await WriteAsync("a.txt", "0123456789");

        await using var content = (await Client.GetContent("a.txt", Cancellation)).ShouldNotBeNull();

        (content.CanSeek, content.CanWrite, content.Length).ShouldBe((true, false, 10));
        content.Position = 7;
        new StreamReader(content).ReadToEnd().ShouldBe("789");
    }

    [Fact]
    public async Task What_is_not_there_has_no_content_and_no_model()
    {
        await WriteAsync("in/a.txt", "a");

        foreach (var path in new[] { "b.txt", "in/b.txt", "no/a.txt", "in", "in/a.txt/b.txt" })
        {
            (await Client.GetContent(path, Cancellation)).ShouldBeNull(path);
            (await Client.GetModel<Scan>(path, Cancellation)).ShouldBeNull(path);
            (await Client.GetModel<int?>(path, Cancellation)).ShouldBeNull(path);
        }
    }

    [Fact]
    public async Task A_folder_is_not_replaced_by_content()
    {
        await WriteAsync("in/a.txt", "a");

        await Should.ThrowAsync<IOException>(() => WriteAsync("in", "text"));

        (await ReadAsync("in/a.txt")).ShouldBe("a");
        GetNames(string.Empty).ShouldBe(["in"]);
    }

    [Fact]
    public async Task A_model_is_JSON_in_the_settings_of_the_volumes()
    {
        await Client.WriteModel("scan.json", new Scan("a", 2), Cancellation);

        FileSystem.File.ReadAllText(PathOf("scan.json")).ShouldBe("""{"name":"a","pages":2}""");
        (await Client.GetModel<Scan>("scan.json", Cancellation)).ShouldBe(new Scan("a", 2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"name\":")]
    [InlineData("[1]")]
    public async Task What_is_not_a_model_is_an_exception(string content)
    {
        await WriteAsync("scan.json", content);

        await Should.ThrowAsync<JsonException>(() => Client.GetModel<Scan>("scan.json", Cancellation));
    }

    [Fact]
    public async Task A_model_that_cannot_be_serialised_leaves_nothing()
    {
        await Should.ThrowAsync<NotSupportedException>(() => Client.WriteModel("in/a.json", new Broken(), Cancellation));
        await Should.ThrowAsync<ArgumentNullException>(() => Client.WriteModel<Scan?>("in/a.json", null, Cancellation));

        GetNames(string.Empty).ShouldBeEmpty();
    }

    /// <summary>Half of a content must not be there under the name of the entity, and not under another one.</summary>
    [Fact]
    public async Task Content_that_cannot_be_read_to_its_end_changes_nothing()
    {
        await WriteAsync("in/a.txt", "before");
        using var content = new SlowStream(static () => throw new InvalidDataException("broken"));

        (await Should.ThrowAsync<InvalidDataException>(() => Client.WriteContent("in/a.txt", content, Cancellation))).Message.ShouldBe("broken");

        (await ReadAsync("in/a.txt")).ShouldBe("before");
        GetNames("in").ShouldBe(["a.txt"]);
    }

    [Fact]
    public async Task A_write_that_is_cancelled_changes_nothing()
    {
        await WriteAsync("in/a.txt", "before");
        using var cancellation = new CancellationTokenSource();
        using var content = new SlowStream(cancellation.Cancel);

        await Should.ThrowAsync<OperationCanceledException>(() => Client.WriteContent("in/a.txt", content, cancellation.Token));

        (await ReadAsync("in/a.txt")).ShouldBe("before");
        GetNames("in").ShouldBe(["a.txt"]);
    }

    /// <summary>Only inside one folder, and so on one disk, the new file takes the place of the old one in a single step.</summary>
    [Fact]
    public async Task Content_is_written_next_to_its_file_and_nobody_sees_it_before_its_end()
    {
        await WriteAsync("in/a.txt", "before");
        string?[] names = [];
        using var content = new SlowStream(() => names = GetNames("in"));

        await Client.WriteContent("in/a.txt", content, Cancellation);

        names.Length.ShouldBe(2);
        names.ShouldContain("a.txt");
        names.ShouldContain(static name => FileStorage.IsPartial(name!));
        (await ReadAsync("in/a.txt")).ShouldBe("xx");
        GetNames("in").ShouldBe(["a.txt"]);
    }

    [Fact]
    public async Task A_listing_has_all_files_that_start_with_the_text()
    {
        foreach (var path in new[] { "in/a.txt", "in/2026/01/b.txt", "in/2026/c.txt", "inbox/d.txt", "index.txt", "out/in/e.txt", ".hidden" })
        {
            await WriteAsync(path, path);
        }

        FileSystem.Directory.CreateDirectory(PathOf("in/empty"));

        (await ListAsync("in/")).ShouldBe(["in/2026/01/b.txt", "in/2026/c.txt", "in/a.txt"]);
        (await ListAsync("in")).ShouldBe(["in/2026/01/b.txt", "in/2026/c.txt", "in/a.txt", "inbox/d.txt", "index.txt"]);
        (await ListAsync("in/2026/0")).ShouldBe(["in/2026/01/b.txt"]);
        (await ListAsync("in/a.txt")).ShouldBe(["in/a.txt"]);
        (await ListAsync("in.")).ShouldBeEmpty();
        (await ListAsync("IN/")).ShouldBeEmpty();
        (await ListAsync("no/")).ShouldBeEmpty();
        (await ListAsync(string.Empty)).ShouldBe([".hidden", "in/2026/01/b.txt", "in/2026/c.txt", "in/a.txt", "inbox/d.txt", "index.txt", "out/in/e.txt"]);
    }

    [Fact]
    public async Task Each_path_of_a_long_listing_opens_its_file()
    {
        var paths = Enumerable.Range(0, 2_500).Select(static number => $"{number % 3}/{number:0000}.txt").Order(StringComparer.Ordinal).ToArray();

        foreach (var folder in new[] { "0", "1", "2" })
        {
            FileSystem.Directory.CreateDirectory(PathOf(folder));
        }

        foreach (var path in paths)
        {
            FileSystem.File.WriteAllText(PathOf(path), path);
        }

        var listed = await ListAsync(string.Empty);

        listed.ShouldBe(paths);
        (await ReadAsync(listed[1_234])).ShouldBe(listed[1_234]);
    }

    /// <summary>The folders are listed while the caller works on the files before them, which can take long.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_disk_that_is_removed_during_a_listing_is_an_exception_and_not_a_short_list(bool keepsFolder)
    {
        WriteThreeFolders();
        var listed = 0;

        await Should.ThrowAsync<DirectoryNotFoundException>(async () =>
        {
            await foreach (var path in Client.GetItems(string.Empty, Cancellation))
            {
                if (listed++ == 0)
                {
                    FileSystem.Directory.Move(Folder, Folder + "-away");
                    _ = keepsFolder ? FileSystem.Directory.CreateDirectory(Folder) : null;
                }
            }
        });

        listed.ShouldBe(1_000);
    }

    [Fact]
    public async Task A_folder_that_is_deleted_during_a_listing_is_left_out()
    {
        WriteThreeFolders();
        var listed = new List<string>();

        await foreach (var path in Client.GetItems(string.Empty, Cancellation))
        {
            if (listed.Count == 0)
            {
                FileSystem.Directory.Delete(PathOf(path[0] == '0' ? "1" : "0"), recursive: true);
            }

            listed.Add(path);
        }

        listed.Count.ShouldBe(2_000);
    }

    [Fact]
    public async Task A_cancelled_listing_is_an_exception_and_not_a_short_list()
    {
        await WriteAsync("a.txt", "a");
        await WriteAsync("b.txt", "b");
        using var cancellation = new CancellationTokenSource();
        var listed = 0;

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (var path in Client.GetItems(string.Empty, cancellation.Token))
            {
                listed++;
                await cancellation.CancelAsync();
            }
        });

        listed.ShouldBe(1);
    }

    [Fact]
    public async Task A_client_with_a_folder_works_only_there()
    {
        await WriteAsync("tenants/a/x.txt", "a");
        await WriteAsync("tenants/ab/x.txt", "ab");
        var client = CreateClient("tenants/a");

        (await client.GetItems(string.Empty, Cancellation).ToArrayAsync(Cancellation)).ShouldBe(["x.txt"]);
        using var content = new MemoryStream("new"u8.ToArray());
        await client.WriteContent("y/z.txt", content, Cancellation);

        (await ReadAsync("tenants/a/y/z.txt")).ShouldBe("new");
        await Should.ThrowAsync<ArgumentException>(() => client.GetContent("../ab/x.txt", Cancellation));
    }

    /// <summary>For each method, on each system.</summary>
    [Theory]
    [InlineData("../a.txt")]
    [InlineData("in/../../a.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("//server/share/a.txt")]
    [InlineData(@"\\server\share\a.txt")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("C:a.txt")]
    [InlineData("a.txt:stream")]
    [InlineData(@"in\a.txt")]
    [InlineData("in//a.txt")]
    [InlineData("in/")]
    [InlineData("in/a.txt.")]
    [InlineData("in /a.txt")]
    [InlineData("in/NUL")]
    [InlineData("in/nul.tar.gz")]
    [InlineData("com1/a.txt")]
    [InlineData("in/a?.txt")]
    [InlineData("in/a\0.txt")]
    [InlineData("in/a\uFFFD.txt")]
    [InlineData("in/.0123456789abcdef0123456789abcdef.partial")]
    public async Task A_path_that_could_lead_elsewhere_is_refused(string path)
    {
        await WriteAsync("in/a.txt", "a");

        await Should.ThrowAsync<ArgumentException>(() => Client.GetContent(path, Cancellation));
        await Should.ThrowAsync<ArgumentException>(() => WriteAsync(path, "text"));
        await Should.ThrowAsync<ArgumentException>(() => Client.GetModel<Scan>(path, Cancellation));
        await Should.ThrowAsync<ArgumentException>(() => Client.WriteModel(path, new Scan("a", 1), Cancellation));
        GetNames(string.Empty).ShouldBe(["in"]);
        GetNames("in").ShouldBe(["a.txt"]);
    }

    [Theory]
    [InlineData("../")]
    [InlineData("/")]
    [InlineData("/etc/")]
    [InlineData("C:/Windows/")]
    [InlineData("in//")]
    [InlineData("in /")]
    [InlineData("nul/")]
    [InlineData("a*")]
    public void A_listing_of_a_refused_folder_is_an_exception(string path)
    {
        Should.Throw<ArgumentException>(() => Client.GetItems(path, Cancellation));
    }

    /// <summary>An empty answer would say that all entities are gone, and a new folder would be in the place of a disk.</summary>
    [Fact]
    public async Task Without_the_folder_of_the_volume_everything_is_an_exception()
    {
        FileSystem.Directory.Delete(Folder);

        (await Should.ThrowAsync<DirectoryNotFoundException>(() => Client.GetContent("in/a.txt", Cancellation))).Message.ShouldContain(Folder);
        await Should.ThrowAsync<DirectoryNotFoundException>(() => Client.GetModel<Scan>("a.json", Cancellation));
        await Should.ThrowAsync<DirectoryNotFoundException>(() => WriteAsync("in/a.txt", "a"));
        await Should.ThrowAsync<DirectoryNotFoundException>(() => ListAsync("in/"));
        FileSystem.Directory.Exists(Folder).ShouldBeFalse();
    }

    /// <summary>As many files as a listing hands over at once in each of the folders 0, 1 and 2.</summary>
    protected void WriteThreeFolders()
    {
        foreach (var folder in new[] { "0", "1", "2" })
        {
            FileSystem.Directory.CreateDirectory(PathOf(folder));

            for (var number = 0; number < 1_000; number++)
            {
                FileSystem.File.WriteAllText(PathOf($"{folder}/{number}.txt"), string.Empty);
            }
        }
    }

    protected string PathOf(string name) => FileSystem.Path.Join(Folder, name.Replace('/', FileSystem.Path.DirectorySeparatorChar));

    protected async Task WriteAsync(string path, string text)
    {
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
        await Client.WriteContent(path, content, Cancellation);
    }

    protected async Task<string?> ReadAsync(string path)
    {
        await using var content = await Client.GetContent(path, Cancellation);
        return content is null ? null : await new StreamReader(content).ReadToEndAsync(Cancellation);
    }

    protected async Task<string[]> ListAsync(string path)
    {
        return [.. (await Client.GetItems(path, Cancellation).ToArrayAsync(Cancellation)).Order(StringComparer.Ordinal)];
    }

    protected string?[] GetNames(string folder)
    {
        return [.. FileSystem.Directory.EnumerateFileSystemEntries(PathOf(folder)).Select(FileSystem.Path.GetFileName).Order(StringComparer.Ordinal)];
    }

    private protected IVolumeClient CreateClient(string? rootPath = null)
    {
        _services ??= new ServiceCollection()
            .AddLogging()
            .AddSingleton(FileSystem)
            .AddCrumble()
            .AddFileVolume("scans", Folder)
            .BuildServiceProvider();
        return _services.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext(), new VolumeContext("scans", rootPath));
    }

    protected sealed record Scan(string Name, int Pages);

    private sealed record VolumeContext(string? VolumeKey, string? RootPath) : IVolumeContext;

    private sealed class Broken
    {
        public Type Model => typeof(Broken);
    }

    /// <summary>Gives two letters one after the other, as a download can. Something happens between them.</summary>
    private sealed class SlowStream(Action between) : Stream
    {
        private int _count;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_count == 1)
            {
                between();
            }

            buffer[offset] = (byte)'x';
            return _count++ < 2 ? 1 : 0;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
