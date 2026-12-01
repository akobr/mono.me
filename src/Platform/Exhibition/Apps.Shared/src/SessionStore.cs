namespace _42.Platform.Exhibition.Apps.Shared;

// The state of every visitor in every tenant, in memory, by the session of the visitor (the GUID of the header
// X-Exhibition-Session) and the key of the tenant. An action creates an entry, a read never does, so a caller who only
// reads takes no memory. An entry goes when it was not used for twenty minutes, and the least recently used one goes
// when a new one would be more than two thousand. A state is never changed in place: a change puts a new one.
public sealed class SessionStore<TState>
    where TState : class
{
    public const int Capacity = 2000;

    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(20);

    private readonly Lock _gate = new();
    private readonly Dictionary<(Guid Session, string Tenant), LinkedListNode<Entry>> _entries = [];

    // In the order of their last use: the first one is the next to go.
    private readonly LinkedList<Entry> _byUse = new();
    private readonly TimeProvider _time;

    public SessionStore(TimeProvider time)
    {
        _time = time;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    // The state of a session in a tenant, or null when no action has started one. Makes no entry; a read of an entry
    // counts as its use.
    public SessionState<TState>? Find(Guid session, string tenant)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            RemoveExpired(now);

            return _entries.TryGetValue((session, tenant), out var node) ? Use(node, now) : null;
        }
    }

    // One action: the change gets the state of the session in the tenant, or the empty state, and answers the new
    // state, or null to leave everything as it is. A new state is stored, and starts the session's entry when there
    // was none. Changes run one at a time, so two actions of one session never lose each other's work. Answers what
    // the session holds afterwards, null for none.
    //
    // The change also gets the moment of the change: the store's own reading of the clock, which is the start of an
    // entry that the change starts. An action takes it as its time, so everything it answers is of one moment. The
    // store takes no moment from its caller: a reading from outside the lock could be older than the last use of
    // another entry, and the expiry relies on the order of the last uses.
    public SessionState<TState>? Change(Guid session, string tenant, TState empty, Func<TState, DateTimeOffset, TState?> change)
    {
        ArgumentNullException.ThrowIfNull(empty);
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            RemoveExpired(now);

            var key = (session, tenant);
            _entries.TryGetValue(key, out var node);

            if (change(node?.Value.State ?? empty, now) is not { } state)
            {
                return node is null ? null : Use(node, now);
            }

            if (node is null)
            {
                if (_entries.Count >= Capacity)
                {
                    Remove(_byUse.First!);
                }

                node = _byUse.AddLast(new Entry(key, state, now));
                _entries.Add(key, node);
            }
            else
            {
                node.Value.State = state;
            }

            return Use(node, now);
        }
    }

    private SessionState<TState> Use(LinkedListNode<Entry> node, DateTimeOffset now)
    {
        node.Value.UsedAt = now;

        if (node.Next is not null)
        {
            _byUse.Remove(node);
            _byUse.AddLast(node);
        }

        return new SessionState<TState>(node.Value.State, node.Value.StartedAt);
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        while (_byUse.First is { } oldest && now - oldest.Value.UsedAt >= Expiry)
        {
            Remove(oldest);
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _byUse.Remove(node);
        _entries.Remove(node.Value.Key);
    }

    private sealed class Entry
    {
        public Entry((Guid Session, string Tenant) key, TState state, DateTimeOffset startedAt)
        {
            Key = key;
            State = state;
            StartedAt = startedAt;
            UsedAt = startedAt;
        }

        public (Guid Session, string Tenant) Key { get; }

        public TState State { get; set; }

        public DateTimeOffset StartedAt { get; }

        public DateTimeOffset UsedAt { get; set; }
    }
}
