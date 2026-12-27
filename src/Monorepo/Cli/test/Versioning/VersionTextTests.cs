using _42.Monorepo.Cli.Versioning;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Versioning;

public class VersionTextTests
{
    [Theory]
    [InlineData("1.0", "1.0.0")]
    [InlineData("0.1-alpha", "0.1.0-alpha")]
    [InlineData("1.0-beta.1", "1.0.0-beta.1")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3-beta.1", "1.2.3-beta.1")]
    [InlineData("1.0.2147483647", "1.0.2147483647")]
    public void AVersionWithTwoOrThreeParts_IsRead(string text, string expected)
    {
        VersionText.TryParse(text, out var version).ShouldBeTrue();

        version.ToString().ShouldBe(expected);
        VersionText.Parse(text).ShouldBe(version);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("1.0.0.1")]
    [InlineData("2")]
    [InlineData("v1.0")]
    [InlineData(" 1.0")]
    [InlineData("1.0.2147483648")]
    [InlineData("")]
    [InlineData(null)]
    public void AnyOtherText_IsRefused(string? text)
    {
        VersionText.TryParse(text, out _).ShouldBeFalse();
        Should.Throw<FormatException>(() => VersionText.Parse(text!));
    }
}
