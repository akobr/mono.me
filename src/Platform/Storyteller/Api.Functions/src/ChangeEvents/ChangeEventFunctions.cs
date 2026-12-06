using System.Text.Json;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The source of the change events (spec 424-49, sections 4 and 6): the change-feed trigger on the container
// organizations, which turns the change records into the events of the views' logs, and the replay of the groups it
// parked. The trigger is off unless the deployment turns it on (AzureWebJobs.ProcessChangeRecords.Disabled), and it does
// nothing while ChangeEvents:Enabled is false. Its connection CosmosDbChanges is configured even then, so the binding
// indexes. A failure must reach the host to be retried: the exception middleware completes a non-HTTP invocation that
// failed with a mapped exception, so one of those is rethrown wrapped.
public class ChangeEventFunctions
{
    private readonly ChangeRecordProcessor _processor;
    private readonly ChangeRecordReplayer _replayer;
    private readonly IOptions<ChangeEventsOptions> _options;
    private readonly ILogger<ChangeEventFunctions> _logger;

    public ChangeEventFunctions(
        ChangeRecordProcessor processor,
        ChangeRecordReplayer replayer,
        IOptions<ChangeEventsOptions> options,
        ILogger<ChangeEventFunctions> logger)
    {
        _processor = processor;
        _replayer = replayer;
        _options = options;
        _logger = logger;
    }

    // Every write of organizations comes through here (the change feed cannot be filtered); only the change records are
    // read. A failing view is parked by the processor, so only a failure to park fails the batch, and that batch is
    // tried again (at most a minute apart) rather than skipped: skipping it would lose its records.
    [Function(nameof(ProcessChangeRecords))]
    [ExponentialBackoffRetry(-1, "00:00:02", "00:01:00")]
    public async Task ProcessChangeRecords(
        [CosmosDBTrigger(
            CosmosConstants.DatabaseName,
            CosmosConstants.OrganizationsContainerName,
            Connection = ChangeEventNames.ChangesConnection,
            LeaseContainerName = CosmosConstants.LeasesContainerName,
            LeaseContainerPrefix = ChangeEventNames.LeaseContainerPrefix,
            CreateLeaseContainerIfNotExists = false,
            MaxItemsPerInvocation = 100,
            FeedPollDelay = 2000)]
        IReadOnlyList<JsonElement> documents,
        CancellationToken cancellationToken)
    {
        if (!_options.Value.Enabled)
        {
            // a second guard beside the host's switch: records written before the feature was turned off are dropped
            var dropped = documents.Count(ChangeRecordDocuments.IsChangeRecord);

            if (dropped > 0)
            {
                _logger.LogWarning("{Count} change records were dropped: ChangeEvents:Enabled is false while the trigger runs.", dropped);
            }

            return;
        }

        try
        {
            var records = ChangeRecordDocuments.Read(
                documents,
                (id, exception) => _logger.LogError(exception, "The change record {RecordId} cannot be read and was skipped; its events are lost.", id));

            if (records.Count > 0)
            {
                await _processor.ProcessAsync(records, cancellationToken);
            }
        }
        catch (StorytellerException exception)
        {
            throw new ChangeEventProcessingException($"The change records of a batch of {documents.Count} documents failed: {exception.Message}", exception);
        }
    }

    // The groups the trigger parked, read back by their ids. A replay that fails parks its records again, later each
    // time, while they exist (ChangeRecordReplayer), and completes this message; it throws only when that fails or the
    // records expire first, so the queue retries the message (host.json: maxDequeueCount) and then poisons it.
    [Function(nameof(ReplayChangeRecords))]
    public async Task ReplayChangeRecords(
        [QueueTrigger(ChangeEventNames.ParkedQueue)] string message,
        CancellationToken cancellationToken)
    {
        if (!ChangeRecordParkedMessage.TryParse(message, out var parked))
        {
            // a retry cannot make it valid, so it is dropped instead of ending in the poison queue
            _logger.LogError("A message of parked change records is not valid and was dropped: {Message}", message);
            return;
        }

        try
        {
            await _replayer.ReplayAsync(parked, cancellationToken);
        }
        catch (StorytellerException exception)
        {
            throw new ChangeEventProcessingException(
                $"The replay of {parked.RecordIds.Count} parked change records of {parked.Organization}/{parked.PartitionKey} failed: {exception.Message}",
                exception);
        }
    }

    // The runtime moves a message here after its last failed replay: its records are not appended again. The message is
    // logged as it is, so it can be put back on the parked queue by hand while its records still exist.
    [Function(nameof(AbandonChangeRecords))]
    public void AbandonChangeRecords([QueueTrigger(ChangeEventNames.ParkedPoisonQueue)] string message)
    {
        if (!ChangeRecordParkedMessage.TryParse(message, out var parked))
        {
            _logger.LogError("A poisoned message of parked change records is not valid: {Message}", message);
            return;
        }

        _logger.LogError(
            "The replay of {Count} parked change records of {Organization}/{PartitionKey} failed for good; their events are lost unless the message is put back on the queue {Queue} while they exist: {RecordIds}. The message: {Message}",
            parked.RecordIds.Count,
            parked.Organization,
            parked.PartitionKey,
            ChangeEventNames.ParkedQueue,
            string.Join(", ", parked.RecordIds),
            message);
    }
}
