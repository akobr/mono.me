namespace _42.Platform.Storyteller.ChangeEvents;

public static class ChangeEventNames
{
    // The storage queue of the references of parked records (ChangeRecordParkedMessage), and where the Functions
    // runtime moves a message after its last failed delivery (maxDequeueCount of host.json).
    public const string ParkedQueue = "change-records-parked";
    public const string ParkedPoisonQueue = ParkedQueue + "-poison";

    // The storage queue of the deliveries to webhooks and Event Grid (ChangeEventDeliveryMessage): the signals of the
    // processor, the retries of failed pages and the next pages, and its poison queue, whose function sends a poisoned
    // message once more later.
    public const string DeliveryQueue = "change-event-deliveries";
    public const string DeliveryPoisonQueue = DeliveryQueue + "-poison";

    // The connection of the change-feed trigger (CosmosDbChanges__accountEndpoint, ...), configured even while the
    // feature is off so the binding indexes.
    public const string ChangesConnection = "CosmosDbChanges";

    // The prefix of the trigger's leases in the container leases, which later consumers of the feed share.
    public const string LeaseContainerPrefix = "change-events.";
}
