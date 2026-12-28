using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace _42.Platform.Cli.Services;

// Remembers the address of the request a client of sform's IHttpClientFactory sends last, so that a request that fails
// without an answer (a refused connection, a name that does not resolve, a timeout) can be reported with the service it
// was meant for: the API, or the sign-in service and its discovery. Registered for every client (Startup); sform sends
// its requests one after the other, so the last one started is the one that failed. Being in front of every such request,
// it also stops one over https on a system without OpenSSL, before .NET ends the process.
public sealed class RequestTargetHandler : DelegatingHandler
{
    // An option of a request that is no part of the command, such as the background read of sform's own configuration: it
    // may run next to the command's requests, and its address is never the one that failed.
    internal static readonly HttpRequestOptionsKey<bool> IsUntracked = new("sform.untracked");

    private static string? _lastTarget;

    private readonly Func<bool> _isOpenSslMissing;

    public RequestTargetHandler()
        : this(() => OpenSsl.IsMissing)
    {
    }

    internal RequestTargetHandler(Func<bool> isOpenSslMissing)
    {
        _isOpenSslMissing = isOpenSslMissing;
    }

    // The scheme, host and port of the last request sent; null before the first.
    public static string? LastTarget => Volatile.Read(ref _lastTarget);

    internal static void Reset()
    {
        Volatile.Write(ref _lastTarget, null);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.RequestUri is { IsAbsoluteUri: true } uri && !(request.Options.TryGetValue(IsUntracked, out var isUntracked) && isUntracked))
        {
            Volatile.Write(ref _lastTarget, uri.GetLeftPart(UriPartial.Authority));
        }

        if (request.RequestUri is { IsAbsoluteUri: true } target && target.Scheme == Uri.UriSchemeHttps)
        {
            OpenSsl.Require(_isOpenSslMissing());
        }

        return base.SendAsync(request, cancellationToken);
    }
}
