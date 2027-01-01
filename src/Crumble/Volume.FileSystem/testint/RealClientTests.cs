using System.Diagnostics;
using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.FileSystem.IntegrationTests;

/// <summary>What only a real file system shows: links, open files, rights, and names that .NET cannot write.</summary>
public sealed class RealClientTests : FileClientTests, IDisposable
{
    private readonly TemporaryFolder _temporary = new(LateTimes.Root);

    protected override string Folder => _temporary.Volume;

    protected override IFileSystem FileSystem => _temporary.FileSystem;

    private string Secret => FileSystem.Path.Join(_temporary.Outside, "secret.txt");

    public void Dispose() => _temporary.Dispose();

    [Fact]
    public async Task Nothing_goes_through_a_link_to_a_folder()
    {
        FileSystem.File.WriteAllText(Secret, "secret");
        await WriteAsync("in/a.txt", "a");
        FileSystem.CreateFolderLink(PathOf("link"), _temporary.Outside);
        FileSystem.CreateFolderLink(PathOf("in/link"), _temporary.Outside);
        FileSystem.CreateFolderLink(PathOf("inside"), PathOf("in"));

        foreach (var path in new[] { "link/secret.txt", "in/link/secret.txt", "inside/a.txt", "link/new/file.txt", "link" })
        {
            (await Should.ThrowAsync<ArgumentException>(() => Client.GetContent(path, Cancellation))).Message.ShouldContain("link");
            await Should.ThrowAsync<ArgumentException>(() => WriteAsync(path, "text"));
        }

        (await ListAsync(string.Empty)).ShouldBe(["in/a.txt"]);
        (await ListAsync("link/")).ShouldBeEmpty();
        (await ListAsync("in/link/")).ShouldBeEmpty();
        FileSystem.Directory.EnumerateFileSystemEntries(_temporary.Outside).ShouldBe([Secret]);
        FileSystem.File.ReadAllText(Secret).ShouldBe("secret");
    }

    [Fact]
    public async Task Nothing_goes_through_a_link_to_a_file()
    {
        FileSystem.File.WriteAllText(Secret, "secret");

        try
        {
            FileSystem.File.CreateSymbolicLink(PathOf("link.txt"), Secret);
            FileSystem.File.CreateSymbolicLink(PathOf("nothing.txt"), PathOf("no.txt"));
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("This account may not create a symbolic link.");
        }

        foreach (var path in new[] { "link.txt", "nothing.txt" })
        {
            await Should.ThrowAsync<ArgumentException>(() => Client.GetContent(path, Cancellation));
            await Should.ThrowAsync<ArgumentException>(() => WriteAsync(path, "text"));
        }

        (await ListAsync(string.Empty)).ShouldBeEmpty();
        FileSystem.File.ReadAllText(Secret).ShouldBe("secret");
    }

    /// <summary>A listing remembers the folders, and opens each one when the caller has worked on the files before it.</summary>
    [Fact]
    public async Task A_folder_that_becomes_a_link_during_a_listing_is_left_out()
    {
        FileSystem.File.WriteAllText(Secret, "secret");
        WriteThreeFolders();
        var listed = new List<string>();

        await foreach (var path in Client.GetItems(string.Empty, Cancellation))
        {
            if (listed.Count == 0)
            {
                foreach (var other in new[] { "0", "1", "2" }.Where(folder => folder[0] != path[0]))
                {
                    FileSystem.Directory.Delete(PathOf(other), recursive: true);
                    FileSystem.CreateFolderLink(PathOf(other), _temporary.Outside);
                }
            }

            listed.Add(path);
        }

        listed.Count.ShouldBe(1_000);
        listed.ShouldNotContain(static path => path.Contains("secret"));
    }

    [Fact]
    public async Task The_folder_of_the_volume_can_be_a_link()
    {
        FileSystem.Directory.Delete(Folder);
        FileSystem.CreateFolderLink(Folder, _temporary.Outside);

        await WriteAsync("in/a.txt", "a");

        (await ReadAsync("in/a.txt")).ShouldBe("a");
        (await ListAsync(string.Empty)).ShouldBe(["in/a.txt"]);
    }

    /// <summary>The paths follow the file system, and a listing has the names as they are.</summary>
    [Fact]
    public async Task Upper_and_lower_case_are_one_file_only_on_Windows()
    {
        await WriteAsync("In/Report.txt", "first");

        (await ReadAsync("in/report.txt")).ShouldBe(OperatingSystem.IsWindows() ? "first" : null);
        await WriteAsync("in/report.txt", "second");

        (await ListAsync(string.Empty)).ShouldBe(OperatingSystem.IsWindows() ? ["In/report.txt"] : ["In/Report.txt", "in/report.txt"]);
        (await ListAsync("in/")).ShouldBe(OperatingSystem.IsWindows() ? [] : ["in/report.txt"]);
    }

    [Fact]
    public async Task A_reader_keeps_its_content_while_the_file_is_replaced()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not replace a file that is open.");
        await WriteAsync("a.txt", "before");
        await using var content = (await Client.GetContent("a.txt", Cancellation)).ShouldNotBeNull();

        await WriteAsync("a.txt", "after, and longer");

        (await new StreamReader(content).ReadToEndAsync(Cancellation)).ShouldBe("before");
        (await ReadAsync("a.txt")).ShouldBe("after, and longer");
    }

    [Fact]
    public async Task On_Windows_a_writer_waits_for_a_reader()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to replace a file that is open.");
        await WriteAsync("a.txt", "before");
        await using var content = (await Client.GetContent("a.txt", Cancellation)).ShouldNotBeNull();

        var writing = WriteAsync("a.txt", "after");
        await Task.Delay(300, Cancellation);
        writing.IsCompleted.ShouldBeFalse();
        await content.DisposeAsync();
        await writing;

        (await ReadAsync("a.txt")).ShouldBe("after");
        GetNames(string.Empty).ShouldBe(["a.txt"]);
    }

    [Fact]
    public async Task On_Windows_a_writer_gives_up_when_the_file_stays_open()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to replace a file that is open.");
        await WriteAsync("a.txt", "before");
        await using var content = (await Client.GetContent("a.txt", Cancellation)).ShouldNotBeNull();

        (await Should.ThrowAsync<IOException>(() => WriteAsync("a.txt", "after"))).Message.ShouldContain("must close its stream first");

        (await ReadAsync("a.txt")).ShouldBe("before");
        GetNames(string.Empty).ShouldBe(["a.txt"]);
    }

    /// <summary>It is the same exception as the one of an open file, but waiting does not help.</summary>
    [Fact]
    public async Task On_Windows_a_file_that_may_not_be_written_fails_at_once()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "On Linux the rights of the folder count, and not the ones of the file.");
        await WriteAsync("a.txt", "before");
        FileSystem.File.SetAttributes(PathOf("a.txt"), FileAttributes.ReadOnly);
        var time = Stopwatch.StartNew();

        await Should.ThrowAsync<UnauthorizedAccessException>(() => WriteAsync("a.txt", "after"));

        time.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
        GetNames(string.Empty).ShouldBe(["a.txt"]);
        FileSystem.File.SetAttributes(PathOf("a.txt"), FileAttributes.Normal);
    }

    /// <summary>The usual way to hand over files. The other program can have the old file open, and delete it before anybody looks.</summary>
    [Fact]
    public async Task A_program_that_reads_and_deletes_each_file_does_not_disturb_the_writers()
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        end.CancelAfter(TimeSpan.FromSeconds(3));
        var reading = Task.Run(
            () =>
            {
                while (!end.IsCancellationRequested)
                {
                    try
                    {
                        FileSystem.File.ReadAllText(PathOf("a.txt"));
                        FileSystem.File.Delete(PathOf("a.txt"));
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // nothing is there, or the next one is just coming
                    }
                }
            },
            Cancellation);
        var writers = Enumerable.Range(0, 2).Select(_ => Task.Run(
            async () =>
            {
                while (!end.IsCancellationRequested)
                {
                    await WriteAsync("a.txt", "text");
                }
            },
            Cancellation)).ToArray();

        await Task.WhenAll([reading, .. writers]);

        GetNames(string.Empty).ShouldBeSubsetOf(["a.txt"]);
    }

    /// <summary>For Linux the name is too long in its bytes, and Windows has room for it.</summary>
    [Fact]
    public async Task A_file_whose_name_is_too_long_for_the_system_is_not_there()
    {
        var name = new string('\u017E', 200);

        (await ReadAsync(name)).ShouldBeNull();
        (await ReadAsync($"{name}/a.txt")).ShouldBeNull();

        if (OperatingSystem.IsWindows())
        {
            await WriteAsync(name, "text");
            (await ReadAsync(name)).ShouldBe("text");
        }
        else
        {
            await Should.ThrowAsync<PathTooLongException>(() => WriteAsync(name, "text"));
        }
    }

    [Fact]
    public async Task Readers_never_see_half_a_content()
    {
        await WriteAsync("a.txt", new string('a', 50_000));
        using var end = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(
            async () =>
            {
                var count = 0;

                for (; !end.IsCancellationRequested; count++)
                {
                    var text = (await ReadAsync("a.txt")).ShouldNotBeNull();
                    text.Length.ShouldBe(50_000);
                    text.ShouldBe(new string(text[0], 50_000));

                    // with a reader at each moment, a writer on Windows would never get its turn
                    await Task.Delay(5, Cancellation);
                }

                return count;
            },
            Cancellation)).ToArray();
        var writers = new[] { 'b', 'c' }.Select(letter => Task.Run(
            async () =>
            {
                for (var count = 0; count < 100; count++)
                {
                    await WriteAsync("a.txt", new string(letter, 50_000));
                }
            },
            Cancellation)).ToArray();

        try
        {
            await Task.WhenAll(writers);
        }
        finally
        {
            // also after a writer has failed, because nobody may use the folder when the test deletes it
            await end.CancelAsync();
            await ((Task)Task.WhenAll(readers)).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        }

        (await Task.WhenAll(readers)).ShouldAllBe(static count => count > 0);
        GetNames(string.Empty).ShouldBe(["a.txt"]);
    }

    [Fact]
    public async Task A_file_that_somebody_has_for_itself_alone_is_an_exception()
    {
        await WriteAsync("a.txt", "a");
        await using var writer = FileSystem.FileStream.New(PathOf("a.txt"), FileMode.Open, FileAccess.Write, FileShare.None);

        await Should.ThrowAsync<IOException>(() => Client.GetContent("a.txt", Cancellation));
    }

    [Fact]
    public async Task What_may_not_be_read_is_an_exception_and_not_missing()
    {
        Assert.SkipUnless(FolderRights.AreChecked(_temporary), "The rights of a folder do not hold for this user.");
        await WriteAsync("closed/a.txt", "{}");
        await WriteAsync("open/b.txt", "b");

        using (FolderRights.Deny(_temporary, PathOf("closed")))
        {
            await Should.ThrowAsync<UnauthorizedAccessException>(() => Client.GetContent("closed/a.txt", Cancellation));
            await Should.ThrowAsync<UnauthorizedAccessException>(() => Client.GetModel<Scan>("closed/a.txt", Cancellation));
            (await ListAsync(string.Empty)).ShouldBe(["open/b.txt"]);
            (await ListAsync("closed/")).ShouldBeEmpty();
        }

        using (FolderRights.Deny(_temporary, Folder))
        {
            await Should.ThrowAsync<UnauthorizedAccessException>(() => ListAsync(string.Empty));
        }

        (await ListAsync(string.Empty)).ShouldBe(["closed/a.txt", "open/b.txt"]);
    }

    /// <summary>With nothing but folders in it, the volume would look empty.</summary>
    [Fact]
    public async Task A_volume_that_can_only_be_listed_is_an_exception_and_not_empty()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows everybody may enter a folder.");
        Assert.SkipUnless(FolderRights.AreChecked(_temporary), "The rights of a folder do not hold for this user.");
        await WriteAsync("closed/in/a.txt", "a");
        await WriteAsync("open/b.txt", "b");

        using (FolderRights.DenyEntry(_temporary, Folder))
        {
            await Should.ThrowAsync<UnauthorizedAccessException>(() => ListAsync(string.Empty));
        }

        using (FolderRights.DenyEntry(_temporary, PathOf("closed")))
        {
            (await ListAsync(string.Empty)).ShouldBe(["open/b.txt"]);
        }
    }

    /// <summary>One file with a broken time must not hide all the others.</summary>
    [Fact]
    public async Task A_file_with_a_time_that_is_too_late_for_DotNet_is_a_file_like_the_others()
    {
        await WriteAsync("a.txt", "a");
        await WriteAsync("in/late.txt", "late");
        FileSystem.SetLateTime(PathOf("in/late.txt"));

        (await ListAsync(string.Empty)).ShouldBe(["a.txt", "in/late.txt"], ignoreOrder: true);
        (await ReadAsync("in/late.txt")).ShouldBe("late");
    }

    [Fact]
    public async Task A_short_name_of_Windows_is_refused()
    {
        await WriteAsync("long name of a folder/a.txt", "a");
        Assert.SkipUnless(FileSystem.Directory.Exists(PathOf("LONGNA~1")), "This disk has no short names.");

        (await Should.ThrowAsync<ArgumentException>(() => Client.GetContent("LONGNA~1/a.txt", Cancellation))).Message.ShouldContain("another name");
        await Should.ThrowAsync<ArgumentException>(() => WriteAsync("LONGNA~1/b.txt", "b"));
        (await ListAsync("LONGNA~1/")).ShouldBeEmpty();
        await WriteAsync("new~1.txt", "fine");
        (await ReadAsync("new~1.txt")).ShouldBe("fine");
    }

    /// <summary>Opening it would wait until somebody writes into it.</summary>
    [Fact]
    public async Task A_pipe_is_an_empty_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no pipes in a folder.");
        Links.Run("mkfifo", PathOf("pipe"));

        var reading = ReadAsync("pipe");

        (await reading.WaitAsync(TimeSpan.FromSeconds(20), Cancellation)).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Names_that_no_path_can_have_are_not_listed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not have such names.");
        await WriteAsync("in/a.txt", "a");
        Links.Run("sh", "-c", """cd "$1" && touch "$(printf 'b\377.txt')" 'c:d.txt' 'e.' 'nul' && mkdir "$(printf 'f\377')" 'g\h' && touch 'g\h/i.txt'""", "sh", PathOf("in"));
        GetNames("in").Length.ShouldBe(7);

        (await ListAsync(string.Empty)).ShouldBe(["in/a.txt"]);
    }
}
