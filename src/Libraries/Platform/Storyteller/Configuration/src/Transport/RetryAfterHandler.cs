using _42.Platform.Storyteller.Sdk.Configuring.Polling;

namespace _42.Platform.Storyteller.Sdk.Configuring.Transport;

// Notes the Retry-After of every answer that is an error, below the resilience pipeline: the pipeline waits for it within
// the read, and a read that ReadTimeout ends in that wait leaves no answer to look at.
internal sealed class RetryAfterHandler : DelegatingHandler
{
    private readonly RetryAfterPause _pause;

    public RetryAfterHandler(RetryAfterPause pause, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(pause);

        _pause = pause;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if ((int)response.StatusCode >= 400)
        {
            _pause.Record(response.Headers.RetryAfter);
        }

        return response;
    }
}
