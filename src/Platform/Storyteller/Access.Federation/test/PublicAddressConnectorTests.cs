using System.Net;
using System.Net.Sockets;
using System.Text;

namespace _42.Platform.Storyteller.Access.Federation.UnitTests;

// The connect callback of the clients that call customers' URLs (federation metadata, webhooks): a host without a public
// address is refused with PublicAddressRefusedException inside the handler's HttpRequestException, and an allowed address
// is the one it connects to.
public class PublicAddressConnectorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://127.0.0.1:9/")]
    [InlineData("http://[::1]:9/")]
    [InlineData("http://localhost:9/")]
    [InlineData("http://169.254.169.254/metadata/instance")]
    public async Task AHostWithoutAPublicAddress_IsRefusedBeforeAnyConnection(string url)
    {
        using var client = new HttpClient(new SocketsHttpHandler { ConnectCallback = PublicAddressConnector.ConnectAsync, UseProxy = false });

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync(url, Cancellation));

        var refusal = exception.InnerException.ShouldBeOfType<PublicAddressRefusedException>();
        refusal.Host.Trim('[', ']').ShouldBe(new Uri(url).IdnHost.Trim('[', ']'));
        refusal.Message.ShouldBe($"The host {refusal.Host} has no public address.");
        refusal.HttpRequestError.ShouldBe(HttpRequestError.ConnectionError);
    }

    [Fact]
    public async Task AnAllowedAddress_IsTheOneItConnectsTo()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = listener.AcceptTcpClientAsync(Cancellation);

        await using var stream = await PublicAddressConnector.ConnectAsync(new DnsEndPoint("localhost", port), IPAddress.IsLoopback, Cancellation);
        using var server = await accepted;

        await stream.WriteAsync(Encoding.ASCII.GetBytes("ping"), Cancellation);
        var buffer = new byte[4];
        await server.GetStream().ReadExactlyAsync(buffer, Cancellation);
        Encoding.ASCII.GetString(buffer).ShouldBe("ping");
        IPAddress.IsLoopback(((IPEndPoint)server.Client.RemoteEndPoint!).Address).ShouldBeTrue();
    }

    [Fact]
    public async Task NoAllowedAddressThatAccepts_FailsWithTheLastConnectError()
    {
        // a port nobody listens on: bind one and release it
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var exception = await Should.ThrowAsync<HttpRequestException>(
            () => PublicAddressConnector.ConnectAsync(new DnsEndPoint("127.0.0.1", port), IPAddress.IsLoopback, Cancellation).AsTask());

        exception.ShouldNotBeOfType<PublicAddressRefusedException>();
        exception.Message.ShouldBe("No public address of the host 127.0.0.1 accepted the connection.");
        exception.InnerException.ShouldBeOfType<SocketException>();
    }
}
