using System.Collections.Concurrent;
using Orleans;
using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Reminders that outlive a cluster, as those in Redis do. The reminders in the memory of Orleans end with their cluster.
/// </summary>
internal sealed class KeptReminders : IReminderTable
{
    private readonly ConcurrentDictionary<(GrainId Grain, string Name), ReminderEntry> _rows = new();

    public IEnumerable<ReminderEntry> Rows => _rows.Values;

    public Task<ReminderTableData> ReadRows(GrainId grainId)
    {
        return Task.FromResult(new ReminderTableData(_rows.Values.Where(row => row.GrainId == grainId)));
    }

    public Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        return Task.FromResult(new ReminderTableData(_rows.Values.Where(row => IsBetween(row.GrainId.GetUniformHashCode()))));

        // the range of a silo on the ring: when it does not begin before its end, it goes over zero
        bool IsBetween(uint hash) => begin < end ? hash > begin && hash <= end : hash > begin || hash <= end;
    }

    public Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
    {
        return Task.FromResult(_rows.GetValueOrDefault((grainId, reminderName)));
    }

    public Task<string?> UpsertRow(ReminderEntry entry)
    {
        entry.ETag = Guid.NewGuid().ToString();
        _rows[(entry.GrainId, entry.ReminderName)] = entry;
        return Task.FromResult<string?>(entry.ETag);
    }

    public Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        return Task.FromResult(_rows.TryRemove((grainId, reminderName), out _));
    }

    public Task TestOnlyClearTable()
    {
        _rows.Clear();
        return Task.CompletedTask;
    }
}
