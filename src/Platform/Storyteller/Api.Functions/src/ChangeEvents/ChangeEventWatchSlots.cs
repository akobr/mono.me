using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The waiting watches of each project on this instance, at most MaxConcurrentWatchesPerProject: a waiting watch holds one
// of the instance's few HTTP slots for its whole wait, so one project's watchers cannot take them all.
public sealed class ChangeEventWatchSlots
{
    private readonly int _limit;
    private readonly object _gate = new();
    private readonly Dictionary<(string Organization, string Project), int> _taken = [];

    public ChangeEventWatchSlots(IOptions<ChangeEventsOptions> options)
    {
        _limit = options.Value.MaxConcurrentWatchesPerProject;
    }

    public int Limit => _limit;

    // A slot of the project until the returned lease is disposed, or null when the project has none free.
    public IDisposable? TryTake(string organization, string project)
    {
        var key = (organization, project);

        lock (_gate)
        {
            var taken = _taken.GetValueOrDefault(key);

            if (taken >= _limit)
            {
                return null;
            }

            _taken[key] = taken + 1;
        }

        return new Lease(this, key);
    }

    public int CountOf(string organization, string project)
    {
        lock (_gate)
        {
            return _taken.GetValueOrDefault((organization, project));
        }
    }

    private void Release((string Organization, string Project) key)
    {
        lock (_gate)
        {
            var taken = _taken.GetValueOrDefault(key) - 1;

            if (taken > 0)
            {
                _taken[key] = taken;
            }
            else
            {
                _taken.Remove(key);
            }
        }
    }

    // Disposed twice, it frees its slot once.
    private sealed class Lease(ChangeEventWatchSlots slots, (string Organization, string Project) key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots.Release(key);
            }
        }
    }
}
