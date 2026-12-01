using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The Director as an application sees it: the answer of GET /api/stage, behind the HttpClient of the stage watch. It
// says whether the stage is live, and a test can make it slow, broken or strange.
internal sealed class FakeDirector : HttpMessageHandler
{
    // The base address that the host sets as Exhibition:Director:Url.
    public const string Address = "http://director.test";

    private int _calls;
    private volatile TaskCompletionSource? _hold;

    // Whether the stage is live: the member "live" of the answer.
    public bool Live { get; set; }

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    // The body instead of a stage, for an answer that is not one.
    public string? Body { get; set; }

    // How long an answer takes, in real time: the watch gives up after two seconds.
    public TimeSpan Delay { get; set; }

    // No connection, as while the Director sleeps.
    public bool IsDown { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public Uri? LastAddress { get; private set; }

    // From now on an answer waits until Release, so a test decides when the watch learns it.
    public void Hold()
    {
        _hold ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Release()
    {
        var hold = _hold;
        _hold = null;
        hold?.TrySetResult();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        LastAddress = request.RequestUri;

        if (_hold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (IsDown)
        {
            throw new HttpRequestException("No connection could be made because the Director sleeps.");
        }

        var live = Live ? "true" : "false";
        var state = Live ? "Busy" : "Free";
        var body = Body ?? $$"""{"state":"{{state}}","live":{{live}},"run":null,"recent":[],"now":"2026-12-01T10:00:00Z"}""";

        return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
