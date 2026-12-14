using System.Linq;
using _42.Platform.Cli.Output;
using Net.Codecrete.QrCodeGenerator;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Output;

// The QR code as half-block lines: what a decoder reads back, the size with the quiet zone, and the payload that fits
// no version.
public class QrCodeTextTests
{
    // The complete address of the hosted AuthKit (prod.bicepparam), of Entra ID, and of the hosted admin UI.
    public const string HostedAuthKitAddress = "https://palatial-omen-84.authkit.app/device?user_code=RRGQ-BJVS";
    public const string EntraIdAddress = "https://microsoft.com/devicelogin";
    public const string AdminUiAddress = "https://app.2s.42for.net/";

    [Theory]
    [InlineData(HostedAuthKitAddress)]
    [InlineData(EntraIdAddress)]
    [InlineData(AdminUiAddress)]
    [InlineData("https://auth.example.com/device?user_code=BCDF-GHJK&x=1+2&q=%2B%20y")]
    public void Render_DecodesToThePayload(string payload)
    {
        QrCodeDecoder.Decode(QrCodeText.Render(payload)).ShouldBe(payload);
    }

    [Theory]
    [InlineData(HostedAuthKitAddress, 41, 21)]
    [InlineData(EntraIdAddress, 37, 19)]
    [InlineData(AdminUiAddress, 33, 17)]
    public void Render_HasTheSizeOfItsVersion_WithTheQuietZone(string payload, int columns, int lines)
    {
        var rendered = QrCodeText.Render(payload);

        rendered.Count.ShouldBe(lines);
        rendered.ShouldAllBe(line => line.Length == columns);
    }

    // Four light modules on every side: the first and the last two lines, and the first and the last four columns.
    [Fact]
    public void Render_KeepsTheQuietZoneLight()
    {
        var rendered = QrCodeText.Render(HostedAuthKitAddress);
        var light = new string(' ', QrCodeText.QUIET_ZONE);

        rendered.Take(2).Concat(rendered.TakeLast(2)).ShouldAllBe(line => line.Trim().Length == 0);

        foreach (var line in rendered)
        {
            line[..QrCodeText.QUIET_ZONE].ShouldBe(light);
            line[^QrCodeText.QUIET_ZONE..].ShouldBe(light);
        }
    }

    [Fact]
    public void Render_UsesTheHalfBlocksAndSpacesOnly()
    {
        QrCodeText.Render(HostedAuthKitAddress)
            .SelectMany(line => line)
            .Distinct()
            .ShouldBeSubsetOf(['█', '▀', '▄', ' ']);
    }

    // Lower-case letters keep the payload in byte mode, where version 40 holds 2 331 bytes at Medium.
    [Fact]
    public void Render_APayloadThatFitsNoVersion_Throws()
    {
        Should.Throw<DataTooLongException>(() => QrCodeText.Render("https://example.com/?q=" + new string('a', 3000)));
    }
}
