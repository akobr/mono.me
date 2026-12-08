using System.Text.Json;
using _42.Platform.Storyteller.ChangeEvents;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging;
using Azure.Messaging.EventGrid;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// Sends pages of change events to the deployment's Event Grid topic (spec 424-49, section 9): a custom topic with the
// CloudEvents 1.0 input schema, which receives the events of every organization. Each event keeps its id, source, type,
// subject, time and sequence (an extension attribute), and its data is the watch's JSON without the actor, which Event
// Grid never gets. The topic is reached with ChangeEvents:EventGrid:Key, or else the managed identity (EventGrid Data
// Sender on the topic). A failure of the topic is a result for the delivery's retries, never an exception.
public sealed class EventGridChangeEventSink : IChangeEventGridSink
{
    public const string SequenceAttribute = "sequence";

    private readonly EventGridPublisherClient _client;
    private readonly JsonSerializerOptions _json;
    private readonly ILogger<EventGridChangeEventSink> _logger;

    public EventGridChangeEventSink(EventGridPublisherClient client, JsonSerializerOptions json, ILogger<EventGridChangeEventSink> logger)
    {
        _client = client;
        _json = json;
        _logger = logger;
    }

    // The client of the topic: its key when one is set, else the managed identity of AZURE_CLIENT_ID (DefaultAzureCredential
    // for a developer's sign-in locally).
    public static EventGridPublisherClient CreateClient(ChangeEventGridOptions options, string? managedIdentityClientId, EventGridPublisherClientOptions? clientOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.IsConfigured)
        {
            throw new InvalidOperationException("ChangeEvents:EventGrid:Endpoint is not set.");
        }

        var endpoint = new Uri(options.Endpoint!, UriKind.Absolute);

        if (!string.IsNullOrWhiteSpace(options.Key))
        {
            return new EventGridPublisherClient(endpoint, new AzureKeyCredential(options.Key), clientOptions);
        }

        TokenCredential credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ManagedIdentityClientId = string.IsNullOrWhiteSpace(managedIdentityClientId) ? null : managedIdentityClientId,
        });
        return new EventGridPublisherClient(endpoint, credential, clientOptions);
    }

    // The CloudEvent of the Azure SDK of a change event: the same attributes, the sequence as an extension attribute and
    // the data serialized with the API's JSON options, without the actor.
    public static CloudEvent ToCloudEvent(ChangeCloudEvent change, JsonSerializerOptions json)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(json);

        var data = BinaryData.FromObjectAsJson(change.Data with { Actor = null }, json);
        var cloudEvent = new CloudEvent(change.Source, change.Type, data, change.DataContentType, CloudEventDataFormat.Json)
        {
            Id = change.Id,
            Subject = change.Subject,
            Time = change.Time,
        };

        if (change.Sequence is not null)
        {
            cloudEvent.ExtensionAttributes[SequenceAttribute] = change.Sequence;
        }

        return cloudEvent;
    }

    public async Task<ChangeEventSendResult> SendAsync(IReadOnlyList<ChangeCloudEvent> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (events.Count == 0)
        {
            return ChangeEventSendResult.Delivered();
        }

        try
        {
            using var response = await _client.SendEventsAsync(events.Select(change => ToCloudEvent(change, _json)), cancellationToken);
            return ChangeEventSendResult.Delivered(response.Status);
        }
        catch (RequestFailedException exception)
        {
            _logger.LogWarning(exception, "Event Grid refused {Count} change events: {Status} {ErrorCode}.", events.Count, exception.Status, exception.ErrorCode);
            return new ChangeEventSendResult(
                ChangeEventSendOutcome.Failed,
                exception.Status > 0 ? exception.Status : null,
                exception.Status > 0 ? $"Event Grid answered {exception.Status} ({exception.ErrorCode})." : "Event Grid could not be reached.");
        }
        catch (AggregateException exception)
        {
            // the client's retries ended with failures on the way, each a RequestFailedException without a status
            _logger.LogWarning(exception, "Event Grid could not be reached for {Count} change events.", events.Count);
            return new ChangeEventSendResult(ChangeEventSendOutcome.Failed, null, "Event Grid could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ChangeEventSendResult(ChangeEventSendOutcome.TimedOut, null, "Event Grid did not answer in time.");
        }
        catch (AuthenticationFailedException exception)
        {
            _logger.LogWarning(exception, "The identity of the API could not sign in to Event Grid.");
            return new ChangeEventSendResult(ChangeEventSendOutcome.Failed, null, "The identity of the API could not sign in to Event Grid.");
        }
    }
}
