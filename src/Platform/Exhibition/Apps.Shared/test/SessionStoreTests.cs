using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The state of the visitors: an action starts an entry and a read never does, an entry goes twenty minutes after its
// last use, and the least recently used one goes when the store is full.
public class SessionStoreTests
{
    private const string Tenant = "exe.acme.crm.rocket-skates";
    private const string OtherTenant = "exe.acme.crm.tunnel-painting";
    private const string Empty = "empty";

    private readonly FakeTimeProvider _clock = new(ExhibitStage.BaselineNow);
    private readonly SessionStore<string> _store;

    public SessionStoreTests()
    {
        _store = new SessionStore<string>(_clock);
    }

    [Fact]
    public void ARead_OfASessionThatDidNothing_IsNothing_AndMakesNoEntry()
    {
        for (var index = 0; index < 5000; index++)
        {
            _store.Find(Guid.NewGuid(), Tenant).ShouldBeNull();
        }

        _store.Count.ShouldBe(0);
    }

    [Fact]
    public void AChange_ThatAnswersAState_StartsTheEntry()
    {
        var session = Guid.NewGuid();

        var changed = _store.Change(session, Tenant, Empty, (state, _) => $"{state}+ticket");

        changed.ShouldBe(new SessionState<string>("empty+ticket", ExhibitStage.BaselineNow));
        _store.Find(session, Tenant).ShouldBe(changed);
        _store.Count.ShouldBe(1);
    }

    [Fact]
    public void AChange_ThatAnswersNothing_StartsNoEntry_AndKeepsAnEntryAsItIs()
    {
        var session = Guid.NewGuid();

        _store.Change(session, Tenant, Empty, (_, _) => null).ShouldBeNull();
        _store.Count.ShouldBe(0);

        _store.Change(session, Tenant, Empty, (_, _) => "one");
        _store.Change(session, Tenant, Empty, (_, _) => null).ShouldBe(new SessionState<string>("one", ExhibitStage.BaselineNow));
        _store.Find(session, Tenant)!.State.ShouldBe("one");
    }

    [Fact]
    public void AChange_GetsTheEmptyStateFirst_ThenWhatTheSessionHolds()
    {
        var session = Guid.NewGuid();
        var seen = new List<string>();

        for (var index = 1; index <= 3; index++)
        {
            _store.Change(session, Tenant, Empty, (state, _) =>
            {
                seen.Add(state);
                return $"{index}";
            });
        }

        seen.ShouldBe([Empty, "1", "2"]);
    }

    // An action takes the moment as its time, so what it writes and the start of its session are of one moment. The
    // moment is the store's reading of the clock at the change, whatever the clock said before.
    [Fact]
    public void AChange_GetsTheMoment_ThatStartsItsEntry()
    {
        var session = Guid.NewGuid();
        var moments = new List<DateTimeOffset>();

        _clock.Advance(TimeSpan.FromSeconds(7));
        var started = _store.Change(session, Tenant, Empty, (_, moment) =>
        {
            moments.Add(moment);
            return "one";
        });

        _clock.Advance(TimeSpan.FromMinutes(5));
        _store.Change(session, Tenant, Empty, (_, moment) =>
        {
            moments.Add(moment);
            return null;
        });

        started!.StartedAt.ShouldBe(ExhibitStage.BaselineNow + TimeSpan.FromSeconds(7));
        moments.ShouldBe([started.StartedAt, started.StartedAt + TimeSpan.FromMinutes(5)]);
    }

    [Fact]
    public void TheStart_StaysWhenTheStateChanges()
    {
        var session = Guid.NewGuid();
        _store.Change(session, Tenant, Empty, (_, _) => "one");

        _clock.Advance(TimeSpan.FromMinutes(5));
        var changed = _store.Change(session, Tenant, Empty, (_, _) => "two");

        changed.ShouldBe(new SessionState<string>("two", ExhibitStage.BaselineNow));
    }

    [Fact]
    public void Visitors_AndTenants_NeverSeeEachOthersState()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        _store.Change(first, Tenant, Empty, (_, _) => "first here");
        _store.Change(first, OtherTenant, Empty, (_, _) => "first there");
        _store.Change(second, Tenant, Empty, (_, _) => "second here");

        _store.Find(first, Tenant)!.State.ShouldBe("first here");
        _store.Find(first, OtherTenant)!.State.ShouldBe("first there");
        _store.Find(second, Tenant)!.State.ShouldBe("second here");
        _store.Find(second, OtherTenant).ShouldBeNull();
        _store.Count.ShouldBe(3);
    }

    [Fact]
    public void AnEntry_GoesTwentyMinutesAfterItsLastUse()
    {
        var session = Guid.NewGuid();
        _store.Change(session, Tenant, Empty, (_, _) => "one");

        _clock.Advance(SessionStore<string>.Expiry - TimeSpan.FromSeconds(1));
        _store.Count.ShouldBe(1);

        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.Find(session, Tenant).ShouldBeNull();
        _store.Count.ShouldBe(0);
    }

    // A visitor who watches without acting is still there: the SPA sends the session with every poll.
    [Fact]
    public void ARead_AndAChange_CountAsUse()
    {
        var session = Guid.NewGuid();
        _store.Change(session, Tenant, Empty, (_, _) => "one");

        for (var round = 0; round < 4; round++)
        {
            _clock.Advance(TimeSpan.FromMinutes(15));
            _store.Find(session, Tenant).ShouldNotBeNull();

            _clock.Advance(TimeSpan.FromMinutes(15));
            _store.Change(session, Tenant, Empty, (_, _) => null).ShouldNotBeNull();
        }

        _store.Find(session, Tenant)!.StartedAt.ShouldBe(ExhibitStage.BaselineNow);
    }

    [Fact]
    public void AnExpiredSession_StartsAnew()
    {
        var session = Guid.NewGuid();
        _store.Change(session, Tenant, Empty, (_, _) => "one");

        _clock.Advance(SessionStore<string>.Expiry);
        var again = _store.Change(session, Tenant, Empty, (state, _) => $"{state}+again");

        again.ShouldBe(new SessionState<string>("empty+again", ExhibitStage.BaselineNow + SessionStore<string>.Expiry));
    }

    [Fact]
    public void TheStore_HoldsTwoThousandEntries_AndTheLeastRecentlyUsedGoesFirst()
    {
        var sessions = Enumerable.Range(0, SessionStore<string>.Capacity).Select(_ => Guid.NewGuid()).ToList();

        foreach (var session in sessions)
        {
            _store.Change(session, Tenant, Empty, (_, _) => "kept");
            _clock.Advance(TimeSpan.FromMilliseconds(1));
        }

        _store.Count.ShouldBe(SessionStore<string>.Capacity);

        // The oldest entry is used, so the second oldest is now the one to go.
        _store.Find(sessions[0], Tenant).ShouldNotBeNull();
        _store.Change(Guid.NewGuid(), Tenant, Empty, (_, _) => "new");

        _store.Count.ShouldBe(SessionStore<string>.Capacity);
        _store.Find(sessions[0], Tenant).ShouldNotBeNull();
        _store.Find(sessions[1], Tenant).ShouldBeNull();
        _store.Find(sessions[2], Tenant).ShouldNotBeNull();
    }

    // A read never takes memory, also in a full store: it pushes nobody out.
    [Fact]
    public void AReadOfAnUnknownSession_PushesNobodyOutOfAFullStore()
    {
        var sessions = Enumerable.Range(0, SessionStore<string>.Capacity).Select(_ => Guid.NewGuid()).ToList();

        foreach (var session in sessions)
        {
            _store.Change(session, Tenant, Empty, (_, _) => "kept");
        }

        _store.Find(Guid.NewGuid(), Tenant).ShouldBeNull();
        _store.Change(Guid.NewGuid(), Tenant, Empty, (_, _) => null).ShouldBeNull();

        _store.Count.ShouldBe(SessionStore<string>.Capacity);
        _store.Find(sessions[0], Tenant).ShouldNotBeNull();
    }
}
