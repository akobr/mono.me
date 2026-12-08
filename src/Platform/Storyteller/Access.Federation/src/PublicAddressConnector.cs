using System.Net;
using System.Net.Sockets;

namespace _42.Platform.Storyteller;

// The ConnectCallback of a SocketsHttpHandler that calls URLs of customers (the federation metadata, the webhooks of
// change events): it resolves the host itself, keeps only public addresses (PublicAddressFilter) and connects to an
// address it checked, so neither a private host nor DNS rebinding reaches the platform's own network. It covers HTTP/1.1
// and HTTP/2 only, which run over its stream; HTTP/3 (QUIC) does not, so such a client must not allow it.
public static class PublicAddressConnector
{
    public static ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ConnectAsync(context.DnsEndPoint, PublicAddressFilter.IsPublic, cancellationToken);
    }

    // The connect with another address filter, for the tests on loopback.
    internal static async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, Func<IPAddress, bool> isAllowed, CancellationToken cancellationToken)
    {
        IPAddress[] addresses = IPAddress.TryParse(endPoint.Host.Trim('[', ']'), out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(endPoint.Host, cancellationToken);
        var allowedAddresses = addresses.Where(isAllowed).ToList();

        if (allowedAddresses.Count < 1)
        {
            throw new PublicAddressRefusedException(endPoint.Host);
        }

        Exception? lastError = null;

        foreach (var address in allowedAddresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, endPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException or IOException)
            {
                socket.Dispose();
                lastError = exception;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException($"No public address of the host {endPoint.Host} accepted the connection.", lastError);
    }
}
