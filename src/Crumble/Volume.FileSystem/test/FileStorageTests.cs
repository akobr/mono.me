using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.FileSystem.UnitTests;

/// <summary>The names are the same on each system, so these tests need none.</summary>
public class FileStorageTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("a b.txt")]
    [InlineData(" a")]
    [InlineData(".hidden")]
    [InlineData("..a")]
    [InlineData("příloha č. 1.pdf")]
    [InlineData("😀.txt")]
    [InlineData("#%&{}$!'@+`=~[];,()^")]
    [InlineData("LONGFI~1.TXT")]
    [InlineData("console")]
    [InlineData("com")]
    [InlineData("com10")]
    [InlineData("com1a.txt")]
    [InlineData("a.nul")]
    [InlineData("a.partial")]
    [InlineData(".partial")]
    [InlineData(".0123456789abcdef.partial")]
    [InlineData("0123456789abcdef0123456789abcdef.partial")]
    public void A_usual_name_is_fine(string name)
    {
        FileStorage.IsName(name).ShouldBeTrue();
        FileStorage.IsPath($"in/{name}/{name}").ShouldBeTrue();
        FileStorage.IsPrefix($"in/{name}/{name}").ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a.")]
    [InlineData("a ")]
    [InlineData(" ")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData("a*")]
    [InlineData("a?")]
    [InlineData("a\"")]
    [InlineData("<a")]
    [InlineData("a>")]
    [InlineData("a|b")]
    [InlineData("a\tb")]
    [InlineData("a\u007F")]
    [InlineData("a\u0085")]
    [InlineData("a\uFFFD")]
    [InlineData("CON")]
    [InlineData("prn.txt")]
    [InlineData("Aux")]
    [InlineData("nul.tar.gz")]
    [InlineData("NUL .txt")]
    [InlineData("conin$")]
    [InlineData("CONOUT$.log")]
    [InlineData("com0")]
    [InlineData("COM9.txt")]
    [InlineData("lpt1")]
    [InlineData("COM\u00B9.txt")]
    [InlineData("com\u00B2")]
    [InlineData("LPT\u00B3")]
    [InlineData(".0123456789abcdef0123456789abcdef.partial")]
    [InlineData(".0123456789ABCDEF0123456789abcdef.PARTIAL")]
    public void A_name_that_is_not_one_file_everywhere_is_refused(string name)
    {
        FileStorage.IsName(name).ShouldBeFalse();
        FileStorage.IsPath($"in/{name}").ShouldBeFalse();
        FileStorage.IsPath($"{name}/a").ShouldBeFalse();
        FileStorage.IsPrefix($"{name}/").ShouldBeFalse();
    }

    [Fact]
    public void A_name_has_at_most_255_characters()
    {
        FileStorage.IsName(new string('a', 255)).ShouldBeTrue();
        FileStorage.IsName(new string('a', 256)).ShouldBeFalse();
    }

    /// <summary>In a method, because the results of a theory cannot be stored with half of a character.</summary>
    [Fact]
    public void A_name_with_half_of_a_character_is_refused()
    {
        foreach (var name in new[] { "a\uD83D", "\uDE00a", "\uDE00\uD83D" })
        {
            FileStorage.IsName(name).ShouldBeFalse();
        }
    }

    /// <summary>The last part of a prefix is the beginning of a name only, and it can still become one.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("in/", true)]
    [InlineData("in/a.", true)]
    [InlineData("in/a ", true)]
    [InlineData("in/nul", true)]
    [InlineData("in/a*", false)]
    [InlineData("/", false)]
    [InlineData("in//", false)]
    public void A_prefix_can_end_inside_a_name(string prefix, bool isPrefix)
    {
        FileStorage.IsPrefix(prefix).ShouldBe(isPrefix);
    }

    [Fact]
    public void The_name_of_a_temporary_file_is_one()
    {
        var name = FileStorage.CreatePartialName();

        FileStorage.IsPartial(name).ShouldBeTrue();
        FileStorage.IsName(name).ShouldBeFalse();
        FileStorage.CreatePartialName().ShouldNotBe(name);
    }
}
