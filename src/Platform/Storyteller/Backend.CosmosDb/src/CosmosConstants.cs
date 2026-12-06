namespace _42.Platform.Storyteller;

public class CosmosConstants
{
    public const string DatabaseName = "42.Platform.2S";
    public const string CoreContainerName = "core";

    // The shared container of every organization's data, keyed by /Organization and then /PartitionKey.
    public const string OrganizationsContainerName = "organizations";

    // The leases of the change-feed trigger on organizations (partition key /id, as the trigger requires).
    public const string LeasesContainerName = "leases";

    // The change events of every organization (the logs of the views), keyed like organizations; apart from it, so the
    // writes of the log never wake the change-feed trigger, which reads every write of organizations.
    public const string EventsContainerName = "events";

    // The prefix of the per-organization containers (org.{organization}) of the layout before the shared container;
    // DbCreator refuses a database that still has them.
    public const string LegacyOrganizationContainerNamePrefix = "org.";

    public const int MaxItemCountPerPage = 1000;
}
