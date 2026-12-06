namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// One operation of a transactional batch; the id is null for a stream payload.
public sealed record RecordedOperation(BatchOperationKind Kind, string Id, string IfMatchEtag)
{
    // The create of the change record a write adds as the last operation of its batch (change events on), known by the
    // type of its item: its id prefix "chg." is also the start of every id of a view named "chg".
    public bool IsChangeRecord { get; init; }
}
