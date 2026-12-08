using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The records of a partition in memory, read back by their ids as the real reader does; can fail its next reads.
internal sealed class FakeChangeRecordReader : IChangeRecordReader
{
    private readonly Dictionary<string, ChangeRecord> _records = new(StringComparer.Ordinal);

    public int Reads { get; private set; }

    // The next count reads throw.
    public int FailuresLeft { get; set; }

    public void Add(params ChangeRecord[] records)
    {
        foreach (var record in records)
        {
            _records[record.Id] = record;
        }
    }

    // The record is gone, as after its ttl.
    public void Remove(string recordId) => _records.Remove(recordId);

    public Task<ChangeRecordReadResult> ReadAsync(string organization, string partitionKey, IReadOnlyList<string> recordIds, CancellationToken cancellationToken = default)
    {
        Reads++;

        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new InvalidOperationException("The container is throttled.");
        }

        var records = recordIds.Where(_records.ContainsKey).Select(id => _records[id]).ToList();
        var missing = recordIds.Where(id => !_records.ContainsKey(id)).ToList();
        return Task.FromResult(new ChangeRecordReadResult(records, missing));
    }
}
