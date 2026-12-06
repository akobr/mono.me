using System.Globalization;
using System.Net;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.ChangeEvents;

// A container events (or a database) that does not exist means the feature is not set up: the readers and writers of the
// change events answer 501 ChangeEventsNotConfigured with a hint to run DbCreator, never an empty log or a 500.
internal static class EventsContainerResponses
{
    // Cosmos DB answers a point operation in a container (or a database) that does not exist with 404 and this
    // substatus; a query or a ReadMany reads the container first and answers any 404 for it.
    public const int OwnerResourceNotFound = 1003;

    // A 404 of a read whose session the replica has not reached yet: transient, the container exists.
    public const int ReadSessionNotAvailable = 1002;

    private const string SubStatusHeader = "x-ms-substatus";

    // A 404 of the container or the database, not of an item. A point read (and a batch) answers 404 for a missing item
    // too, so only its substatus tells; a query or a ReadMany never answers 404 for items it does not find.
    public static void ThrowIfContainerIsMissing(ResponseMessage response, string what, bool isPointRead = false)
    {
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            return;
        }

        var subStatus = GetSubStatus(response.Headers);

        if (isPointRead ? subStatus == OwnerResourceNotFound : subStatus != ReadSessionNotAvailable)
        {
            throw ContainerMissing(what);
        }
    }

    public static void ThrowIfContainerIsMissing(TransactionalBatchResponse response, string what)
    {
        if (response.StatusCode == HttpStatusCode.NotFound && GetSubStatus(response.Headers) == OwnerResourceNotFound)
        {
            throw ContainerMissing(what);
        }
    }

    public static int GetSubStatus(Headers headers)
    {
        if (headers.TryGetValue(SubStatusHeader, out var value)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var subStatus))
        {
            return subStatus;
        }

        return 0;
    }

    // What cannot be read or written, as "The change events of acme/crm/default".
    public static FeatureNotConfiguredException ContainerMissing(string what)
    {
        return new FeatureNotConfiguredException(
            $"{what} cannot be read or written: the container '{CosmosConstants.EventsContainerName}' does not exist. Run DbCreator (2sInitDb) to create it.",
            ErrorCodes.ChangeEventsNotConfigured);
    }
}
