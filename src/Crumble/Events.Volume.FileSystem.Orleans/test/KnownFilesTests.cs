using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

public class KnownFilesTests
{
    private static readonly DateTime Time = new(2027, 1, 1, 12, 30, 15, 250, DateTimeKind.Utc);

    /// <summary>
    /// Another number, or another order of the bytes, would make all files of all volumes changed ones after an update of
    /// the application.
    /// </summary>
    [Fact]
    public void The_block_is_the_same_in_each_version()
    {
        var files = new KnownFiles();
        files.Set("in/ä/", KnownFiles.GetName("ž.txt"), KnownFiles.GetStamp(Time, 1_234));

        Convert.ToHexString(files.ToBlock()).ShouldBe("06696E2FC3A42F" + "01000000" + "0CC869C6DE747098" + "1E98A0538DF7EAA4");
    }

    [Fact]
    public void The_block_has_everything_that_is_known()
    {
        var files = new KnownFiles();
        files.Set(string.Empty, 1, 2);
        files.Set("in/", 3, ulong.MaxValue);
        files.Set("in/", 4, 0);
        files.Set("in/", 3, 5);

        var copy = new KnownFiles(files.ToBlock());

        copy.Count.ShouldBe(3);
        copy.Folders.ShouldBe([string.Empty, "in/"]);
        copy.Find(string.Empty, 1).ShouldBe(2ul);
        copy.Find("in/", 3).ShouldBe(5ul);
        copy.Find("in/", 4).ShouldBe(0ul);
        copy.Find("in/", 1).ShouldBeNull();
        copy.Find("out/", 1).ShouldBeNull();
    }

    /// <summary>It is the number in the documentation, from which a user can tell whether the grain storage is enough.</summary>
    [Fact]
    public void A_file_takes_16_bytes()
    {
        var files = new KnownFiles();

        for (var index = 0; index < 1_000; index++)
        {
            files.Set("in/", KnownFiles.GetName($"a file with a longer name, number {index}"), KnownFiles.GetStamp(Time, index));
        }

        files.ToBlock().Length.ShouldBe(16_000 + "in/".Length + 1 + sizeof(int));
    }

    [Fact]
    public void A_time_and_a_length_make_the_stamp()
    {
        var stamp = KnownFiles.GetStamp(Time, 5);

        KnownFiles.GetStamp(Time, 5).ShouldBe(stamp);
        KnownFiles.GetStamp(Time, 6).ShouldNotBe(stamp);
        KnownFiles.GetStamp(Time.AddTicks(1), 5).ShouldNotBe(stamp);
        KnownFiles.GetStamp(new DateTime(5), Time.Ticks).ShouldNotBe(stamp);
    }

    [Fact]
    public void A_folder_keeps_only_the_files_that_are_there()
    {
        var files = new KnownFiles();
        files.Set("in/", 1, 1);
        files.Set("in/", 2, 2);
        files.Set("out/", 3, 3);

        files.Keep("in/", new HashSet<ulong> { 1, 2, 4 }).ShouldBeFalse();
        files.Keep("in/", new HashSet<ulong> { 2 }).ShouldBeTrue();
        files.Find("in/", 1).ShouldBeNull();
        files.Keep("out/", new HashSet<ulong>()).ShouldBeTrue();
        files.Keep("unknown/", new HashSet<ulong>()).ShouldBeFalse();

        files.Folders.ShouldBe(["in/"]);
        files.Count.ShouldBe(1);
    }

    [Fact]
    public void No_block_means_no_files()
    {
        new KnownFiles().Count.ShouldBe(0);
        new KnownFiles([]).Folders.ShouldBeEmpty();
        new KnownFiles().ToBlock().ShouldBeEmpty();
    }
}
