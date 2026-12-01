using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// The client is the last entry of X-Forwarded-For, the one the ingress appended. What a client wrote before it is
// never read.
public sealed class ForwardedHeadersTests
{
    private const string Visitor = "203.0.113.7";
    private const string Neighbor = "203.0.113.8";
    private const string Forged = "198.51.100.1";

    [Fact]
    public async Task TwoLastEntries_GetTwoBuckets()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        await UseUpActionsAsync(host, Visitor);

        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Visitor))).ShouldBe(HttpStatusCode.TooManyRequests);
        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Neighbor))).ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData($"{Forged}, {Visitor}")]
    [InlineData($"{Neighbor}, {Visitor}")]
    [InlineData($"{Forged}, {Neighbor},{Visitor}")]
    [InlineData($"{Visitor}:50123")]
    public async Task ForgedFirstEntry_ChangesNothing(string header)
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        await UseUpActionsAsync(host, Visitor);

        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: header))).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // The other way around: a client that writes somebody else's address does not use up that address's window.
    [Fact]
    public async Task ForgedFirstEntry_DoesNotCountForTheForgedAddress()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        await UseUpActionsAsync(host, $"{Neighbor}, {Visitor}");

        (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: Neighbor))).ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData($"{Forged}, {Visitor}", Visitor)]
    [InlineData(Visitor, Visitor)]
    [InlineData("2001:db8::7", "2001:db8::7")]
    [InlineData("::ffff:203.0.113.7", Visitor)]
    public async Task Endpoint_SeesTheLastEntry(string header, string expected)
    {
        await using var host = await ExhibitionTestHost.StartAsync(behindIngress: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address", forwardedFor: header));

        (await response.Content.ReadAsStringAsync()).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not an address")]
    public async Task WithoutAnAddressInTheHeader_TheConnectionCounts(string? header)
    {
        await using var host = await ExhibitionTestHost.StartAsync(behindIngress: true);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address", forwardedFor: header));

        (await response.Content.ReadAsStringAsync()).ShouldBe(ExhibitionTestHost.Ingress.ToString());
    }

    // The ingress is no known proxy and not on the loopback: with the defaults of ASP.NET Core its header would be
    // ignored, and every visitor would share the ingress's window.
    [Fact]
    public async Task Options_TakeOneEntryOfXForwardedForFromAnySender()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        var options = host.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        options.ForwardedHeaders.ShouldBe(ForwardedHeaders.XForwardedFor);
        options.ForwardLimit.ShouldBe(1);
        options.KnownProxies.ShouldBeEmpty();
        options.KnownIPNetworks.ShouldBeEmpty();
    }

    // ASPNETCORE_FORWARDEDHEADERS_ENABLED adds the middleware of ASP.NET Core in front of the pipeline. Two passes
    // would take two entries, and the second one is the client's own.
    [Fact]
    public async Task HostSwitch_StillTakesOneEntry()
    {
        await using var host = await ExhibitionTestHost.StartAsync(args: ["--ForwardedHeaders_Enabled=true"]);

        using var response = await host.Client.SendAsync(Requests.Get("/api/address", forwardedFor: $"{Forged}, {Visitor}"));

        (await response.Content.ReadAsStringAsync()).ShouldBe(Visitor);
    }

    [Fact]
    public void ClientAddress_WithoutAConnectionAddress_IsUnknown()
    {
        ClientAddress.Of(new DefaultHttpContext()).ShouldBe(ClientAddress.Unknown);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8::7", "2001:db8::7")]
    public void ClientAddress_IsTheSameForBothFormsOfAnIPv4Address(string connection, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(connection);

        ClientAddress.Of(context).ShouldBe(expected);
    }

    private static async Task UseUpActionsAsync(ExhibitionTestHost host, string forwardedFor)
    {
        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things", forwardedFor: forwardedFor))).ShouldBe(HttpStatusCode.OK);
        }
    }
}
