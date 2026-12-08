using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The watch of a view's change events (spec 424-49, section 7) over a log in memory and a clock of the test: the order
// of the checks (the access before anything is read, then 501, then the request's own values), the sealed resume token,
// the long poll on the head monitor (one head read per interval for every waiter of a view, the empty page at the
// deadline, a token the instance does not see yet, 410, a client that went away), the cap of waiting watches (also for a
// watch that scans events it does not see, and the first token of a watch without one), the types and the restriction
// of a machine, the scopes of each kind, and the callers without credentials. Users get the role check of a Release
// build in every build where a test needs it (UserRoleChecks.Enforce); Debug builds (DEV_AUTH) serve requests without
// an identity.
public class ChangeEventsHttpTests
{
    private const string Org = "acme";
    private const string Project = "billing";
    private const string View = "default";

    // Where the ASP.NET Core integration keeps the HttpContext of an invocation (FunctionContext.GetHttpContext).
    private const string HttpContextItem = "HttpRequestContext";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChangeEventLog _log = new();
    private readonly ChangeEventResumeTokenProtector _tokens = new(new InMemoryChangeEventTokenKeyStore());

    // One per test, as one instance has one; created with the options of the test's first handler.
    private ChangeEventHeadMonitor? _monitor;

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    [Fact]
    public async Task AUserWithoutTheRole_IsRefused_BeforeAnythingIsRead()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var http = Http(role: AccountRole.None);

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => Watch(http, User("resumeToken=nonsense&types=bogus&wait=x")));

        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        NothingWasRead();
    }

    [Theory]
    [InlineData(AccountRole.Reader)]
    [InlineData(AccountRole.Contributor)]
    [InlineData(AccountRole.Owner)]
    public async Task EveryRoleFromReader_MayWatch(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");

        var page = await PageOf(Http(role: role), User("wait=0"));

        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(1);
    }

    [Fact]
    public async Task TheFeatureOff_Is501_AfterTheAccessCheck_BeforeAnyRead()
    {
        var off = new ChangeEventsOptions { Enabled = false };

        var exception = await Should.ThrowAsync<FeatureNotConfiguredException>(() => Watch(Http(off), User("resumeToken=nonsense&types=bogus&wait=x")));
        exception.ErrorCode.ShouldBe(ErrorCodes.ChangeEventsNotConfigured);

        // a machine without a read scope is refused first
        await Should.ThrowAsync<AccessDeniedException>(() => Watch(Http(off, scopes: [MachineScope.SecretsRead]), Machine(query: "wait=0")));
        NothingWasRead();
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("djF8YWNtZXxiaWxsaW5nfGRlZmF1bHQ")]
    public async Task AResumeTokenThatDoesNotParse_Is400(string token)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(() => Watch(Http(), User($"resumeToken={token}")));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidResumeToken);
        NothingWasRead();
    }

    // A token cannot be made by hand: the plain form of a token of this view, or a sealed one of another deployment.
    [Fact]
    public async Task AResumeTokenThatIsNotSealedByThisDeployment_Is400()
    {
        var plain = ChangeEventResumeToken.Create(Org, Project, View, 1).Format();
        var foreign = await new ChangeEventResumeTokenProtector(new InMemoryChangeEventTokenKeyStore())
            .ProtectAsync(ChangeEventResumeToken.Create(Org, Project, View, 1), TestContext.Current.CancellationToken);

        foreach (var token in new[] { plain, foreign })
        {
            var exception = await Should.ThrowAsync<InvalidInputException>(() => Watch(Http(), User($"resumeToken={token}")));
            exception.ErrorCode.ShouldBe(ErrorCodes.InvalidResumeToken);
        }

        NothingWasRead();
    }

    [Theory]
    [InlineData(Org, Project, "staging")]
    [InlineData(Org, "payroll", View)]
    [InlineData("globex", Project, View)]
    [InlineData("ACME", Project, View)]
    public async Task AResumeTokenOfAnotherView_Is400(string organization, string project, string view)
    {
        var token = Seal(ChangeEventResumeToken.Create(organization, project, view, 1));

        var exception = await Should.ThrowAsync<InvalidInputException>(() => Watch(Http(), User($"resumeToken={token}")));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidResumeToken);
        NothingWasRead();
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("annotation,annotations")]
    [InlineData("configuration.updated")]
    public async Task AnUnknownType_Is400_AfterTheAccessCheck(string types)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(() => Watch(Http(), User($"types={types}")));
        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidEventType);

        // a machine that may read nothing learns nothing about the value
        await Should.ThrowAsync<AccessDeniedException>(() => Watch(Http(scopes: [MachineScope.SecretsRead]), Machine(query: $"types={types}")));
        NothingWasRead();
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("+3")]
    public async Task AWaitThatIsNoWholeNumberOfSeconds_Is400(string wait)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(() => Watch(Http(), User($"wait={Uri.EscapeDataString(wait)}")));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidQuery);
        NothingWasRead();
    }

    // Release builds refuse a request without credentials (401); Debug builds (DEV_AUTH) serve it, unless a test turns on
    // the role check, which needs the identity.
    [Fact]
    public async Task ARequestWithoutCredentials_IsUnauthorized()
    {
        using (UserRoleChecks.Enforce())
        {
            await Should.ThrowAsync<SecurityTokenException>(() => Watch(Http(), Anonymous("wait=0")));
            NothingWasRead();
        }

        if (DevAuth)
        {
            (await PageOf(Http(), Anonymous("wait=0"))).Events.ShouldBeEmpty();
            return;
        }

        await Should.ThrowAsync<SecurityTokenException>(() => Watch(Http(), Anonymous("wait=0")));
        NothingWasRead();
    }

    [Fact]
    public async Task WithoutAToken_TheWatchStartsAtTheHead()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");

        var page = await PageOf(Http(), User("wait=0"));

        page.Events.ShouldBeEmpty();
        Unseal(page.ResumeToken).ShouldBe(new ChangeEventResumeToken(Org, Project, View, 2));
        _log.Reads.ShouldBe(0, "the head is where the watch starts: nothing after it to read yet");
    }

    [Fact]
    public async Task EventsAfterTheToken_ReturnAtOnce_WithTheTokenOfTheLast()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.ConfigurationChanged, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.KeyValueChanged, "db.host");

        var page = await PageOf(Http(), User($"resumeToken={Token(1)}"));

        page.Events.Select(change => (change.Sequence, change.Subject)).ShouldBe(
        [
            (ChangeEventSequence.Format(2), "rst.a"),
            (ChangeEventSequence.Format(3), "db.host"),
        ]);
        page.Events[0].Type.ShouldBe("net.42for.storyteller.configuration.changed");
        Sequence(page).ShouldBe(3);
    }

    [Fact]
    public async Task APage_HasAtMostMaxEventsPerPage()
    {
        for (var index = 0; index < 5; index++)
        {
            _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, $"rst.a{index}");
        }

        var page = await PageOf(Http(new ChangeEventsOptions { Enabled = true, MaxEventsPerPage = 2 }), User($"resumeToken={Token(0)}"));

        page.Events.Select(change => change.Subject).ShouldBe(["rst.a0", "rst.a1"]);
        Sequence(page).ShouldBe(2);
    }

    [Fact]
    public async Task ATokenWhoseEventsAreGone_Is410()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.c");
        _log.Expire(Org, Project, View, through: 2);

        var exception = await Should.ThrowAsync<GoneException>(() => Watch(Http(), User($"resumeToken={Token(1)}")));

        exception.ErrorCode.ShouldBe(ErrorCodes.ResumeTokenExpired);
    }

    [Fact]
    public async Task WithoutEvents_TheWatchWaits_UntilAPollSeesNewOnes()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        var http = Http();

        var watching = Watch(http, User("wait=10"));
        watching.IsCompleted.ShouldBeFalse();

        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        _time.Advance(Interval);

        var page = await PageOf(watching);
        page.Events.Select(change => change.Subject).ShouldBe(["rst.b"]);
        Sequence(page).ShouldBe(2);
        _log.ReadTokens.ShouldBe(["head-2"], "the read after the poll is in the poll's session");
    }

    [Fact]
    public async Task WithoutEvents_TheWaitEnds_WithAnEmptyPageAndTheSameToken()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        var http = Http();

        var watching = Watch(http, User($"resumeToken={Token(1)}&wait=5"));

        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 1);
        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 2);
        watching.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromSeconds(1));
        var page = await PageOf(watching);

        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(1);
        _log.Reads.ShouldBe(1, "a poll that sees no new head wakes no read");
    }

    [Fact]
    public async Task AWaitAboveTheMaximum_IsCapped()
    {
        var http = Http(new ChangeEventsOptions { Enabled = true, MaxWatchWaitSeconds = 3, DefaultWatchWaitSeconds = 3 });

        var watching = Watch(http, User("wait=600"));
        _time.Advance(TimeSpan.FromSeconds(3));

        (await PageOf(watching)).Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutAWait_TheDefaultApplies()
    {
        var http = Http(new ChangeEventsOptions { Enabled = true, DefaultWatchWaitSeconds = 4 });

        var watching = Watch(http, User());
        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 2);
        watching.IsCompleted.ShouldBeFalse();
        _time.Advance(Interval);

        (await PageOf(watching)).Events.ShouldBeEmpty();
    }

    // A token from an instance that reads a newer replica: this one does not see its sequence yet, and waits as for
    // nothing new instead of answering 410.
    [Fact]
    public async Task ATokenAboveTheHeadThisInstanceSees_IsNotVisibleYet_AndWaits()
    {
        for (var index = 0; index < 5; index++)
        {
            _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, $"rst.a{index}");
        }

        _log.Lag(Org, Project, View, visibleHead: 3);
        var http = Http();

        var watching = Watch(http, User($"resumeToken={Token(5)}&wait=10"));
        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 1);
        watching.IsCompleted.ShouldBeFalse();

        _log.Lag(Org, Project, View, visibleHead: null);
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        _time.Advance(Interval);

        var page = await PageOf(watching);
        page.Events.Select(change => change.Subject).ShouldBe(["rst.b"]);
        Sequence(page).ShouldBe(6);
    }

    [Fact]
    public async Task SeveralWaitersOfAView_ShareOneHeadReadPerInterval()
    {
        var http = Http();
        var watching = Enumerable.Range(0, 3).Select(_ => Watch(http, User("wait=20"))).ToList();
        _log.HeadReads.ShouldBe(3, "each watch starts at the head it reads");

        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 4);
        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 5);

        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _time.Advance(Interval);

        foreach (var request in watching)
        {
            (await PageOf(request)).Events.Select(change => change.Subject).ShouldBe(["rst.a"]);
        }

        _log.HeadReads.ShouldBe(6);
        _log.Reads.ShouldBe(3, "every waiter reads its page once, after the poll that saw the event");
    }

    [Fact]
    public async Task AClientThatWentAway_GetsTheTokenItReached_WithoutAnError()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        using var gone = new CancellationTokenSource();
        var request = User("wait=30");
        ((TestFunctionContext)request.FunctionContext).Token = gone.Token;

        var watching = Watch(Http(), request);
        watching.IsCompleted.ShouldBeFalse();
        await gone.CancelAsync();

        var page = await PageOf(watching);
        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(1);
    }

    // The client's connection ends the wait (HttpContext.RequestAborted of the ASP.NET Core integration): the request
    // frees its slot and leaves the head monitor at once, without an error.
    [Fact]
    public async Task AClientWhoseConnectionCloses_GetsTheTokenItReached_AndFreesItsSlot()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        using var aborted = new CancellationTokenSource();
        var request = User($"resumeToken={Token(1)}&wait=30");
        request.FunctionContext.Items[HttpContextItem] = new DefaultHttpContext { RequestAborted = aborted.Token };
        var slots = new ChangeEventWatchSlots(Options.Create(new ChangeEventsOptions { Enabled = true }));

        var watching = Watch(Http(slots: slots), request);
        await UntilAsync(() => _monitor!.WatchedViews == 1);
        slots.CountOf(Org, Project).ShouldBe(1);
        await aborted.CancelAsync();

        var page = await PageOf(watching);
        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(1);
        slots.CountOf(Org, Project).ShouldBe(0);
        _monitor!.WatchedViews.ShouldBe(0);
    }

    [Fact]
    public async Task MoreWaitingWatchesOfAProjectThanTheCap_Are429_WithRetryAfter()
    {
        var options = new ChangeEventsOptions { Enabled = true, MaxConcurrentWatchesPerProject = 2 };
        var slots = new ChangeEventWatchSlots(Options.Create(options));
        var http = Http(options, slots: slots);

        var first = Watch(http, User("wait=7"));
        var second = Watch(http, User("wait=7"), view: "staging");
        slots.CountOf(Org, Project).ShouldBe(2);

        var exception = await Should.ThrowAsync<TooManyRequestsException>(() => Watch(http, User($"resumeToken={Token(0)}&wait=7")));
        exception.ErrorCode.ShouldBe(ErrorCodes.TooManyWatches);
        exception.RetryAfter.ShouldBe(TimeSpan.FromSeconds(7));

        // another project has its own slots, and a watch with events to answer never waits
        var other = Watch(http, User("wait=7"), project: "payroll");
        other.IsCompleted.ShouldBeFalse();
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        (await PageOf(Http(options, slots: slots), User($"resumeToken={Token(0)}&wait=7"))).Events.ShouldHaveSingleItem();

        _time.Advance(TimeSpan.FromSeconds(7));
        await Task.WhenAll(first, second, other).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        slots.CountOf(Org, Project).ShouldBe(0, "a watch frees its slot when it ends");
    }

    // A watch without a token has nothing to come back with: above the cap it gets its first token at once, at the head
    // it read, so the changes while it waits for a slot are not lost.
    [Fact]
    public async Task AWatchWithoutAToken_AboveTheCap_GetsItsFirstTokenInsteadOf429()
    {
        var options = new ChangeEventsOptions { Enabled = true, MaxConcurrentWatchesPerProject = 1 };
        var slots = new ChangeEventWatchSlots(Options.Create(options));
        var http = Http(options, slots: slots);
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");

        var waiting = Watch(http, User("wait=7"));
        slots.CountOf(Org, Project).ShouldBe(1);

        var page = await PageOf(Watch(http, User("wait=7")));
        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(1);

        // the changes after it are the next request's
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        (await PageOf(http, User($"resumeToken={page.ResumeToken}&wait=7"))).Events.Select(change => change.Subject).ShouldBe(["rst.b"]);

        _time.Advance(TimeSpan.FromSeconds(7));
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    // Filters that leave out whole pages of the log: the watch reads once (MaxScannedPages log pages), then waits for the
    // next poll with a slot like any waiting watch, so a request does not read the log back to back until its deadline.
    [Fact]
    public async Task AWatchThatScansEventsItDoesNotSee_ReadsOncePerPoll_AndHoldsASlot()
    {
        var options = new ChangeEventsOptions { Enabled = true, MaxEventsPerPage = 2 };
        var slots = new ChangeEventWatchSlots(Options.Create(options));
        var http = Http(options, slots: slots);

        for (var index = 0; index < 50; index++)
        {
            _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, $"rst.a{index}");
        }

        var watching = Watch(http, User($"resumeToken={Token(0)}&types=keyvalue&wait=10"));

        // one read of the watcher: 10 log pages of 2 events, then the wait
        await UntilBackInTheWaitAsync(reads: ChangeEventWatcher.MaxScannedPages);
        slots.CountOf(Org, Project).ShouldBe(1);
        watching.IsCompleted.ShouldBeFalse();

        // each poll lets it read one more stretch: 20 events, then the last 10 (5 pages and the empty one after them)
        _time.Advance(Interval);
        await UntilBackInTheWaitAsync(reads: 2 * ChangeEventWatcher.MaxScannedPages);
        _time.Advance(Interval);
        await UntilBackInTheWaitAsync(reads: (2 * ChangeEventWatcher.MaxScannedPages) + 6);
        watching.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromSeconds(6));
        var page = await PageOf(watching);
        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(50);
        _log.Reads.ShouldBe((2 * ChangeEventWatcher.MaxScannedPages) + 6, "a poll that sees no new head wakes no read");
        slots.CountOf(Org, Project).ShouldBe(0);
    }

    [Fact]
    public async Task AUser_WatchesEveryKind_ByDefault()
    {
        AddOneOfEachKind();

        var page = await PageOf(Http(), User($"resumeToken={Token(0)}"));

        page.Events.Select(change => change.Subject).ShouldBe(["rst.a", "db.host", "rst.a", "unt.a.nightly", "rst.b"]);
    }

    [Theory]
    [InlineData("keyvalue", new[] { "db.host" })]
    [InlineData("KeyValue", new[] { "db.host" })]
    [InlineData("configuration.changed", new[] { "rst.a" })]
    [InlineData("annotation", new[] { "rst.a", "unt.a.nightly", "rst.b" })]
    [InlineData("annotation.deleted, keyvalue", new[] { "db.host", "unt.a.nightly" })]
    public async Task TheTypes_KeepTheirEvents_AndTheTokenMovesOverTheOthers(string types, string[] subjects)
    {
        AddOneOfEachKind();

        var page = await PageOf(Http(), User($"resumeToken={Token(0)}&types={Uri.EscapeDataString(types)}"));

        page.Events.Select(change => change.Subject).ShouldBe(subjects);
        Sequence(page).ShouldBe(5);
    }

    [Fact]
    public async Task OnlyEventsLeftOutByTheTypes_KeepTheWatchWaiting()
    {
        var http = Http();
        var watching = Watch(http, User("types=keyvalue&wait=10"));

        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _time.Advance(Interval);
        await UntilBackInTheWaitAsync(reads: 1);
        watching.IsCompleted.ShouldBeFalse();

        _log.Add(Org, Project, View, ChangeEventTypes.KeyValueChanged, "db.host");
        _time.Advance(Interval);

        var page = await PageOf(watching);
        page.Events.Select(change => change.Subject).ShouldBe(["db.host"]);
        Sequence(page).ShouldBe(2);
    }

    // The read scope of every kind asked for, stored on the machine and carried by its credentials; without types, the
    // kinds its scopes read.
    [Theory]
    [InlineData(new[] { MachineScope.AnnotationRead }, null, new[] { "rst.a", "unt.a.nightly", "rst.b" })]
    [InlineData(new[] { MachineScope.AnnotationRead }, "annotation", new[] { "rst.a", "unt.a.nightly", "rst.b" })]
    [InlineData(new[] { MachineScope.AnnotationRead }, "annotation.deleted", new[] { "unt.a.nightly" })]
    [InlineData(new[] { MachineScope.ConfigurationRead }, null, new[] { "db.host", "rst.a" })]
    [InlineData(new[] { MachineScope.ConfigurationRead }, "keyvalue", new[] { "db.host" })]
    [InlineData(new[] { MachineScope.ConfigurationRead }, "configuration", new[] { "rst.a" })]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead }, null, new[] { "rst.a", "db.host", "rst.a", "unt.a.nightly", "rst.b" })]
    public async Task AMachine_WatchesTheKindsOfItsReadScopes(MachineScope[] scopes, string? types, string[] subjects)
    {
        AddOneOfEachKind();
        var query = types is null ? $"resumeToken={Token(0)}" : $"resumeToken={Token(0)}&types={types}";

        var page = await PageOf(Http(scopes: scopes), Machine(query: query));

        page.Events.Select(change => change.Subject).ShouldBe(subjects);
        Sequence(page).ShouldBe(5);
    }

    [Theory]
    [InlineData(new[] { MachineScope.AnnotationRead }, "configuration", "Configuration.Read")]
    [InlineData(new[] { MachineScope.AnnotationRead }, "keyvalue", "Configuration.Read")]
    [InlineData(new[] { MachineScope.AnnotationRead }, "annotation,configuration.changed", "Configuration.Read")]
    [InlineData(new[] { MachineScope.ConfigurationRead }, "annotation", "Annotation.Read")]
    [InlineData(new[] { MachineScope.SecretsRead, MachineScope.ConfigurationWrite }, null, "one of the scopes Annotation.Read or Configuration.Read")]
    public async Task AMachineWithoutTheScopeOfAKind_IsRefused_BeforeAnyRead(MachineScope[] scopes, string? types, string named)
    {
        var query = types is null ? "wait=0" : $"types={types}&wait=0";

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => Watch(Http(scopes: scopes), Machine(query: query)));

        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        exception.Message.ShouldContain(named);
        NothingWasRead();
    }

    // The machine stores every runtime scope, but its credentials carry Annotation.Read only.
    [Fact]
    public async Task AMachine_WatchesOnlyWhatItsCredentialsCarry()
    {
        AddOneOfEachKind();

        var page = await PageOf(Http(), Machine(query: $"resumeToken={Token(0)}", carried: [MachineScope.AnnotationRead]));
        page.Events.Select(change => change.Subject).ShouldBe(["rst.a", "unt.a.nightly", "rst.b"]);

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => Watch(Http(), Machine(query: "types=keyvalue", carried: [MachineScope.AnnotationRead])));
        exception.Message.ShouldContain("which the credentials of the machine do not carry");
    }

    [Fact]
    public async Task ARestrictedMachine_SeesOnlyItsAnnotationAndItsDescendants_AndNoKeyValueEvents()
    {
        AddOneOfEachKind();

        var page = await PageOf(Http(machineAnnotationKey: "rst.a"), Machine(query: $"resumeToken={Token(0)}"));

        page.Events.Select(change => (change.Subject, ChangeEventTypes.GetKind(change.Type))).ShouldBe(
        [
            ("rst.a", ChangeKind.Annotation),
            ("rst.a", ChangeKind.Configuration),
            ("unt.a.nightly", ChangeKind.Annotation),
        ]);
        Sequence(page).ShouldBe(5, "the events it may not see move its token too");
    }

    [Theory]
    [InlineData("keyvalue")]
    [InlineData("annotation,keyvalue")]
    [InlineData("keyvalue.changed")]
    public async Task ARestrictedMachine_AskingForKeyValueEvents_IsRefused_BeforeAnyRead(string types)
    {
        var exception = await Should.ThrowAsync<AccessDeniedException>(() => Watch(Http(machineAnnotationKey: "rst.a"), Machine(query: $"types={types}")));

        exception.ErrorCode.ShouldBe(ErrorCodes.AnnotationRestricted);
        exception.Message.ShouldContain("key/value events span the whole project");
        NothingWasRead();
    }

    // The timing of the changes it may not see does not leak: it waits on as if nothing happened, and its token moves.
    [Fact]
    public async Task ARestrictedMachine_KeepsWaiting_WhileOnlyEventsItMayNotSeeArrive()
    {
        var http = Http(machineAnnotationKey: "rst.a");
        var watching = Watch(http, Machine(query: "wait=6"));

        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        _log.Add(Org, Project, View, ChangeEventTypes.ConfigurationChanged, "sbt.other");
        _time.Advance(Interval);
        await UntilBackInTheWaitAsync(reads: 1);
        watching.IsCompleted.ShouldBeFalse();

        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 3);
        watching.IsCompleted.ShouldBeFalse();
        _log.Reads.ShouldBe(1, "a poll that sees no new head wakes no read");

        _time.Advance(Interval);
        var page = await PageOf(watching);
        page.Events.ShouldBeEmpty();
        Sequence(page).ShouldBe(2);
    }

    // Nor do its tokens tell: asked at once (wait=0) before and after changes it may not see, it gets empty pages whose
    // tokens differ every time and have one length, though the second moved over the changes.
    [Fact]
    public async Task ARestrictedMachine_CannotTellFromItsTokens_WhetherOtherChangesHappened()
    {
        var http = Http(machineAnnotationKey: "rst.a");
        var start = (await PageOf(http, Machine(query: "wait=0"))).ResumeToken;

        var still = await PageOf(http, Machine(query: $"resumeToken={start}&wait=0"));
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
        _log.Add(Org, Project, View, ChangeEventTypes.ConfigurationChanged, "sbt.other");
        var moved = await PageOf(http, Machine(query: $"resumeToken={start}&wait=0"));

        still.Events.ShouldBeEmpty();
        moved.Events.ShouldBeEmpty();
        new[] { start, still.ResumeToken, moved.ResumeToken }.Distinct().Count().ShouldBe(3);
        new[] { start.Length, still.ResumeToken.Length, moved.ResumeToken.Length }.Distinct().ShouldHaveSingleItem();
        ChangeEventResumeToken.TryParse(moved.ResumeToken, out _).ShouldBeFalse("the sequence cannot be read from a token");

        // only the server reads where they are
        Sequence(still).ShouldBe(0);
        Sequence(moved).ShouldBe(2);
    }

    private static TestHttpRequestData User(string? query = null)
    {
        return WithQuery(TestRequests.User(), query);
    }

    // Credentials that carry the given scopes (every scope by default), as the machine validators put them.
    private static TestHttpRequestData Machine(string? query = null, IReadOnlyList<MachineScope>? carried = null)
    {
        return WithQuery(TestRequests.Machine(carried), query);
    }

    private static TestHttpRequestData Anonymous(string? query = null)
    {
        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider());
        return WithQuery(request, query);
    }

    private static TestHttpRequestData WithQuery(TestHttpRequestData request, string? query)
    {
        request.Query.Add(System.Web.HttpUtility.ParseQueryString(query ?? string.Empty));
        return request;
    }

    // The sealed token of this test's view at the sequence.
    private string Token(long sequence) => Seal(ChangeEventResumeToken.Create(Org, Project, View, sequence));

    private string Seal(ChangeEventResumeToken token) => _tokens.ProtectAsync(token).GetAwaiter().GetResult();

    private ChangeEventResumeToken Unseal(string value) => _tokens.TryUnprotectAsync(value).GetAwaiter().GetResult().ShouldNotBeNull();

    private long Sequence(ChangeEventPage page)
    {
        var token = Unseal(page.ResumeToken);
        token.Organization.ShouldBe(Org);
        return token.Sequence;
    }

    private static async Task<ChangeEventPage> PageOf(Task<IActionResult> watching)
    {
        var result = await watching.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ChangeEventPage>();
    }

    // The clock's timers fire inside Advance, the continuations of the waiters on the thread pool: the tests wait for what
    // they see.
    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, "the condition did not come true");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private static Task<IActionResult> Watch(ChangeEventsHttp http, TestHttpRequestData request, string project = Project, string view = View)
    {
        return http.WatchChangeEvents(request, Org, project, view);
    }

    private static Task<ChangeEventPage> PageOf(ChangeEventsHttp http, TestHttpRequestData request) => PageOf(Watch(http, request));

    // A woken watch leaves the head monitor before it reads; after a read that found nothing for it, it waits again, and
    // only then may the clock go on, or the poll it waits for would be due after the advance.
    private async Task UntilBackInTheWaitAsync(int reads)
    {
        await UntilAsync(() => _log.Reads == reads);
        await UntilAsync(() => _monitor!.WatchedViews == 1);
    }

    // Sequences 1-5: an annotation's update and its configuration, a pair, a descendant's delete and another annotation.
    private void AddOneOfEachKind()
    {
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.KeyValueChanged, "db.host");
        _log.Add(Org, Project, View, ChangeEventTypes.ConfigurationChanged, "rst.a");
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationDeleted, "unt.a.nightly");
        _log.Add(Org, Project, View, ChangeEventTypes.AnnotationUpdated, "rst.b");
    }

    private void NothingWasRead()
    {
        _log.HeadReads.ShouldBe(0, "nothing of the log is read before the checks pass");
        _log.Reads.ShouldBe(0, "nothing of the log is read before the checks pass");
    }

    // Users have the role (Reader by default); a machine stores the six runtime scopes, or exactly the given ones, and is
    // restricted to the given annotation. One head monitor and one set of slots per test, as one instance has them.
    private ChangeEventsHttp Http(
        ChangeEventsOptions? options = null,
        AccountRole role = AccountRole.Reader,
        IReadOnlyList<MachineScope>? scopes = null,
        string? machineAnnotationKey = null,
        ChangeEventWatchSlots? slots = null)
    {
        var resolved = Options.Create(options ?? new ChangeEventsOptions { Enabled = true });
        _monitor ??= new ChangeEventHeadMonitor(_log, resolved, _time);

        return new ChangeEventsHttp(
            new RoleAccess(role, machineAnnotationKey, scopes: scopes),
            new ChangeEventWatcher(_log, resolved),
            _monitor,
            slots ?? new ChangeEventWatchSlots(resolved),
            _tokens,
            resolved,
            _time);
    }
}
