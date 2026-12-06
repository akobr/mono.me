using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// An HTTP/1.1 server on a loopback port for the tests of an HTTP client: it keeps every request as it arrived (the request
// line, the headers, the exact body) and answers each with the raw response Respond returns, or never when it returns
// null. Every connection serves one request and is closed.
internal sealed class LocalHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;

    public LocalHttpServer(Func<Request, string?> respond)
    {
        Respond = respond;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public Func<Request, string?> Respond { get; set; }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentQueue<Request> Requests { get; } = new();

    // Completes with each request that arrived, before it is answered.
    public SemaphoreSlim Arrived { get; } = new(0);

    public static string Answer(int status, string reason, params string[] headers)
    {
        var lines = new StringBuilder($"HTTP/1.1 {status} {reason}\r\n");

        foreach (var header in headers)
        {
            lines.Append(header).Append("\r\n");
        }

        return lines.Append("Content-Length: 0\r\nConnection: close\r\n\r\n").ToString();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();

        try
        {
            await _accepting;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // stopped
        }

        _listener.Dispose();
        _stop.Dispose();
        Arrived.Dispose();
    }

    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var line = new List<byte>();
        var buffer = new byte[1];

        while (await stream.ReadAsync(buffer, cancellationToken) == 1)
        {
            if (buffer[0] == '\n')
            {
                return Encoding.ASCII.GetString(line.ToArray()).TrimEnd('\r');
            }

            line.Add(buffer[0]);
        }

        return line.Count == 0 ? null : Encoding.ASCII.GetString(line.ToArray());
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var connection = client;

        try
        {
            var stream = connection.GetStream();
            var requestLine = await ReadLineAsync(stream, _stop.Token);

            if (requestLine is null)
            {
                return;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            while (await ReadLineAsync(stream, _stop.Token) is { Length: > 0 } line)
            {
                var separator = line.IndexOf(':', StringComparison.Ordinal);
                headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }

            var body = new byte[headers.TryGetValue("Content-Length", out var length) ? int.Parse(length, System.Globalization.CultureInfo.InvariantCulture) : 0];
            await stream.ReadExactlyAsync(body, _stop.Token);

            var request = new Request(requestLine, headers, body);
            Requests.Enqueue(request);
            Arrived.Release();

            if (Respond(request) is not { } response)
            {
                // never answer: hold the connection until the client gives up or the server stops
                await Task.Delay(Timeout.Infinite, _stop.Token);
                return;
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), _stop.Token);
            await stream.FlushAsync(_stop.Token);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // the client went away or the server stopped
        }
    }

    internal sealed record class Request(string RequestLine, IReadOnlyDictionary<string, string> Headers, byte[] Body);
}
