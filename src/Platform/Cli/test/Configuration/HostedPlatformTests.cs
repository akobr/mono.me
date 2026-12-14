using _42.Platform.Cli.Configuration;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Configuration;

// The hosted platform is named only for its own API: https, and the host api.2s.42for.net in any case.
public class HostedPlatformTests
{
    [Theory]
    [InlineData("https://api.2s.42for.net/api")]
    [InlineData("HTTPS://API.2S.42FOR.NET/api/")]
    [InlineData(" https://api.2s.42for.net/api ")]
    [InlineData("https://api.2s.42for.net")]
    public void IsHostedApi_ForItsAddress(string baseUrl)
    {
        HostedPlatform.IsHostedApi(baseUrl).ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://api.2s.42for.net/api")]
    [InlineData("https://app.2s.42for.net")]
    [InlineData("https://api.2s.42for.net.example.com/api")]
    [InlineData("https://example.com/api.2s.42for.net")]
    [InlineData("http://localhost:7071/api")]
    [InlineData("api.2s.42for.net/api")]
    [InlineData("/api")]
    [InlineData("")]
    [InlineData(null)]
    public void IsNotHostedApi_ForAnyOtherAddress(string? baseUrl)
    {
        HostedPlatform.IsHostedApi(baseUrl).ShouldBeFalse();
    }

    [Fact]
    public void Addresses_AreTheOnesTheIssueNames()
    {
        HostedPlatform.AdminUi.OriginalString.ShouldBe("https://app.2s.42for.net");
        HostedPlatform.Exhibition.OriginalString.ShouldBe("https://exhibition.2s.42for.net");
        HostedPlatform.Documentation.OriginalString.ShouldBe("https://42for.net/platform/documentation/");
    }
}
