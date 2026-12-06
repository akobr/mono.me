using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The signals of the deliveries (spec 424-49, section 6): after each append of a view's group, one message per enabled
// webhook of the project that takes the view, and one for Event Grid when the deployment has a topic. A signal names the
// view and the head after the append, never an event. The webhooks are read from the store each time (a query of the
// project's partition, no cache): the trigger runs on its own instances, and a change of a webhook must reach it at once.
// A failure to send fails the group, which is tried again and signals again; a duplicate signal costs the delivery a
// cursor read.
//
// Unlike the spec, a webhook with Types is signalled for a group of none of its types too: its delivery only moves the
// cursor over them. Its cursor then follows the head, instead of resting until the next event of its types and reading
// the whole history in between (pages of passed events, or a failed delivery when that history had expired).
public sealed class ChangeEventDeliverySignals : IChangeEventSignals
{
    private readonly IWebhookEndpointStore _endpoints;
    private readonly IChangeEventDeliveryQueue _queue;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly ILogger<ChangeEventDeliverySignals> _logger;

    public ChangeEventDeliverySignals(
        IWebhookEndpointStore endpoints,
        IChangeEventDeliveryQueue queue,
        IOptions<ChangeEventsOptions> options,
        ILogger<ChangeEventDeliverySignals>? logger = null)
    {
        _endpoints = endpoints;
        _queue = queue;
        _options = options;
        _logger = logger ?? NullLogger<ChangeEventDeliverySignals>.Instance;
    }

    public async Task SignalAsync(ChangeEventAppendedGroup group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);

        // records without changes have no events, and nothing to deliver
        if (group.Append.Ranges.Count == 0)
        {
            return;
        }

        var from = group.Append.Ranges.Min(range => range.FirstSequence);
        var through = Math.Max(group.Append.Head, group.Append.Ranges.Max(range => range.LastSequence));
        var signalled = 0;

        foreach (var endpoint in await _endpoints.ListAsync(group.Organization, group.Project, cancellationToken))
        {
            if (!endpoint.Enabled || !endpoint.Covers(group.View))
            {
                continue;
            }

            await _queue.SendAsync(
                ChangeEventDeliveryMessage.ForWebhook(group.Organization, group.Project, group.View, endpoint.Id, from, through),
                TimeSpan.Zero,
                cancellationToken);
            signalled++;
        }

        if (_options.Value.EventGrid?.IsConfigured == true)
        {
            await _queue.SendAsync(
                ChangeEventDeliveryMessage.ForEventGrid(group.Organization, group.Project, group.View, from, through),
                TimeSpan.Zero,
                cancellationToken);
            signalled++;
        }

        if (signalled > 0)
        {
            _logger.LogDebug(
                "{Count} deliveries of {Organization}/{Project}/{View} signalled through {Through}.",
                signalled,
                group.Organization,
                group.Project,
                group.View,
                through);
        }
    }
}
