using System.Net;
using System.Net.Http.Headers;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// Posts a signed page to a webhook over the client ChangeEventWebhookClient.HttpClientName: HTTP/1.1, the headers of
// Standard Webhooks, a timeout of ChangeEvents:Webhooks:TimeoutSeconds for the answer's headers, and the answer's body
// disposed unread. The outcome is what the delivery decides on: 2xx delivered, 410 gone, any other answer or a failure on
// the way failed, no answer in time timed out, a host without a public address or a URL against the rules refused. The
// rules of the URL are checked again before each post, as a URL stored while ChangeEvents:Webhooks:AllowPrivateNetworks
// was on (http, another port) must not be posted to once it is off. The URL never reaches a message or a log, only the
// host and the fingerprint do.
public sealed class HttpWebhookSender : IWebhookSender
{
    private readonly IHttpClientFactory _clients;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<HttpWebhookSender> _logger;

    public HttpWebhookSender(
        IHttpClientFactory clients,
        IOptions<ChangeEventsOptions> options,
        TimeProvider timeProvider,
        ILogger<HttpWebhookSender> logger)
    {
        _clients = clients;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private ChangeEventWebhookOptions Webhooks => _options.Value.Webhooks ?? new ChangeEventWebhookOptions();

    private TimeSpan Timeout => TimeSpan.FromSeconds(Webhooks.TimeoutSeconds);

    public async Task<ChangeEventSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var problem = WebhookRules.FindUrlProblem(request.Url, Webhooks.AllowPrivateNetworks);

        if (problem is not null || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url))
        {
            return new ChangeEventSendResult(
                ChangeEventSendOutcome.Refused,
                null,
                $"The URL of the webhook at {request.Host} is not allowed: {problem ?? "it must be an absolute URL."} Give the webhook a URL that is.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new ReadOnlyMemoryContent(request.Body),
        };

        message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(ChangeEventWebhookClient.ContentType);
        message.Headers.UserAgent.ParseAdd(ChangeEventWebhookClient.UserAgent);
        message.Headers.TryAddWithoutValidation(WebhookSignatures.IdHeader, request.MessageId);
        message.Headers.TryAddWithoutValidation(WebhookSignatures.TimestampHeader, request.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        message.Headers.TryAddWithoutValidation(WebhookSignatures.SignatureHeader, request.Signature);
        message.Options.Set(ChangeEventWebhookClient.RequestMark, true);

        var timeout = Timeout;
        using var deadline = new CancellationTokenSource(timeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var client = _clients.CreateClient(ChangeEventWebhookClient.HttpClientName);

        try
        {
            // only the status matters: the body is disposed unread with the answer
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            var status = (int)response.StatusCode;

            return status switch
            {
                >= 200 and <= 299 => ChangeEventSendResult.Delivered(status),
                (int)HttpStatusCode.Gone => new ChangeEventSendResult(ChangeEventSendOutcome.Gone, status, "The receiver answered 410 Gone."),
                _ => new ChangeEventSendResult(ChangeEventSendOutcome.Failed, status, $"The receiver answered {status}."),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ChangeEventSendResult(ChangeEventSendOutcome.TimedOut, null, $"The receiver did not answer within {timeout.TotalSeconds:0} seconds.");
        }
        catch (HttpRequestException exception) when (FindRefusal(exception) is { } refusal)
        {
            _logger.LogDebug("The delivery {Request} was refused: {Reason}", request, refusal.Message);
            return new ChangeEventSendResult(ChangeEventSendOutcome.Refused, null, refusal.Message);
        }
        catch (HttpRequestException exception)
        {
            // the handler's messages name the host and port at most, but the delivery's own words are shown instead
            _logger.LogDebug(exception, "The delivery {Request} failed on the way.", request);
            return new ChangeEventSendResult(ChangeEventSendOutcome.Failed, null, $"The request to {request.Host} failed ({exception.HttpRequestError}).");
        }
    }

    private static PublicAddressRefusedException? FindRefusal(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PublicAddressRefusedException refusal)
            {
                return refusal;
            }
        }

        return null;
    }
}
