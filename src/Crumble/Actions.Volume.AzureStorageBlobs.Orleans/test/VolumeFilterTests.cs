using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

public class VolumeFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("/")]
    [InlineData("\\")]
    public void No_filter_is_every_entity(string? pattern)
    {
        var filter = new VolumeFilter(pattern);

        filter.Prefix.ShouldBeEmpty();
        foreach (var path in new[] { "a", "a/b/c.txt", "/a", "a//b", "../a", "C:/a", ".hidden", "a\\b", " ", "a." })
        {
            filter.Matches(path).ShouldBeTrue(path);
        }
    }

    [Theory]
    [InlineData("*.txt", "a.txt", true)]
    [InlineData("*.txt", "in/a.txt", false)]
    [InlineData("*.txt", "a.TXT", false)]
    [InlineData("**/*.txt", "a.txt", true)]
    [InlineData("**/*.txt", "in/2026/a.txt", true)]
    [InlineData("in/*.txt", "in/a.txt", true)]
    [InlineData("in/*.txt", "In/a.txt", false)]
    [InlineData("in/*.txt", "in/2026/a.txt", false)]
    [InlineData("in/**", "in/2026/a.txt", true)]
    [InlineData("in/", "in/2026/a.txt", true)]
    [InlineData("in/", "inbox/a.txt", false)]
    [InlineData("in/*/a-*.txt", "in/2026/a-1.txt", true)]
    [InlineData("in/*/a-*.txt", "in/2026/b-1.txt", false)]
    [InlineData("/in/*.txt", "in/a.txt", true)]
    [InlineData("in\\*.txt", "in/a.txt", true)]
    [InlineData("in/a.txt", "in/a.txt", true)]
    [InlineData("in/a.txt", "in/a.txt.bak", false)]
    [InlineData("**", "in/a.txt", true)]
    [InlineData("**/a.txt", "C:/in/a.txt", true)]
    [InlineData("in/*.*", "in/README", true)]
    [InlineData("in/a*.*", "in/abc", false)]
    [InlineData("in/*.txt", "in//a.txt", true)]
    public void A_filter_is_a_glob_from_the_beginning_of_the_path(string pattern, string path, bool expected)
    {
        new VolumeFilter(pattern).Matches(path).ShouldBe(expected);
    }

    /// <summary>A listing for this trigger alone has none of these names. One for another trigger of the volume can have them.</summary>
    [Theory]
    [InlineData("in//2026/a.txt")]
    [InlineData("/in/2026/a.txt")]
    [InlineData("in/./2026/a.txt")]
    [InlineData("in/b/../2026/a.txt")]
    public void A_path_that_begins_in_another_way_does_not_match(string path)
    {
        new VolumeFilter("in/2026/*.txt").Matches(path).ShouldBeFalse();
    }

    [Theory]
    [InlineData("in/2026/**/*.pdf", "in/2026/")]
    [InlineData("in/invoice-*.pdf", "in/invoice-")]
    [InlineData("/in/", "in/")]
    [InlineData("in\\a.txt", "in/a.txt")]
    [InlineData("*.txt", "")]
    public void The_text_before_the_first_wildcard_is_the_prefix(string pattern, string expected)
    {
        new VolumeFilter(pattern).Prefix.ShouldBe(expected);
    }

    [Theory]
    [InlineData("in//*.txt")]
    [InlineData("in//")]
    [InlineData("./*.txt")]
    [InlineData("in/../*.txt")]
    [InlineData("..")]
    public void A_filter_that_matches_nothing_is_refused(string pattern)
    {
        Should.Throw<ArgumentException>(() => new VolumeFilter(pattern)).Message.ShouldContain($"'{pattern}'");
    }
}
