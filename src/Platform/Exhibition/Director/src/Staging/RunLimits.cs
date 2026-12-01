using _42.Platform.Exhibition.Director.Hosting;

namespace _42.Platform.Exhibition.Director.Staging;

// The counters of the limits on starts. They live in the memory of this process and begin again with it. Not safe for
// threads: the stage calls it inside its lock.
internal sealed class RunLimits
{
    private static readonly TimeSpan VisitorWindow = TimeSpan.FromHours(1);

    private readonly DirectorLimitOptions _options;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _visitors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _scenariosToday = new(StringComparer.Ordinal);

    private DateOnly _day;
    private int _today;
    private DateTimeOffset? _lastStart;

    public RunLimits(DirectorLimitOptions options)
    {
        _options = options;
    }

    // Null when a start may pass. The limit that closes the stage the longest answers first: a visitor who waits
    // twenty seconds for a stage that is closed for the day has waited for nothing.
    public LimitRefusal? Check(string visitor, string scenario, DateTimeOffset now)
    {
        Roll(now);

        if (_today >= _options.RunsPerDay)
        {
            return new LimitRefusal(DirectorErrorCodes.DailyLimit, UntilTomorrow(now));
        }

        if (_scenariosToday.GetValueOrDefault(scenario) >= _options.RunsPerScenarioPerDay)
        {
            return new LimitRefusal(DirectorErrorCodes.ScenarioLimit, UntilTomorrow(now));
        }

        if (_visitors.TryGetValue(visitor, out var starts) && starts.Count >= _options.RunsPerVisitorPerHour)
        {
            return new LimitRefusal(DirectorErrorCodes.VisitorLimit, starts.Peek() + VisitorWindow - now);
        }

        var between = TimeSpan.FromSeconds(_options.SecondsBetweenStarts);

        if (_lastStart is { } last && now - last < between)
        {
            return new LimitRefusal(DirectorErrorCodes.TooSoon, last + between - now);
        }

        return null;
    }

    public void Record(string visitor, string scenario, DateTimeOffset now)
    {
        Roll(now);

        _today++;
        _scenariosToday[scenario] = _scenariosToday.GetValueOrDefault(scenario) + 1;
        _lastStart = now;

        if (!_visitors.TryGetValue(visitor, out var starts))
        {
            starts = new Queue<DateTimeOffset>();
            _visitors[visitor] = starts;
        }

        starts.Enqueue(now);
    }

    private static TimeSpan UntilTomorrow(DateTimeOffset now)
    {
        var tomorrow = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
        return tomorrow - now;
    }

    // A new day of UTC empties the daily counters; starts older than an hour leave the visitors' windows, and a
    // visitor without a start leaves the memory.
    private void Roll(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(now.UtcDateTime);

        if (day != _day)
        {
            _day = day;
            _today = 0;
            _scenariosToday.Clear();
        }

        foreach (var (visitor, starts) in _visitors.ToList())
        {
            while (starts.Count > 0 && now - starts.Peek() >= VisitorWindow)
            {
                starts.Dequeue();
            }

            if (starts.Count == 0)
            {
                _visitors.Remove(visitor);
            }
        }
    }
}
