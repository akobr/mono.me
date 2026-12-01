using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The wait of a request for a read of the platform (Exhibition:Refresh:WaitBudget, two seconds). With a snapshot or a
// list of an earlier read at hand, a request waits for a read in flight only until that read is two seconds old, then
// answers from what it has, as it is, and the read goes on for the requests after it. Without one it waits for the
// read. Found against a real platform that was down: every request waited ten seconds and more for the library's
// retries, though the application held a good snapshot.
public class WaitBudgetTests
{
    private const string Motto = "If it can explode, we already sell it.";
    private const string NewMotto = "Now with fewer explosions.";
    private const string OwnLogs = "_42.Platform.Exhibition";

    private static readonly TimeSpan IdleConfiguration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleTenants = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WaitBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    // Real time in which a request that should still wait could have answered.
    private static readonly TimeSpan Meanwhile = TimeSpan.FromMilliseconds(200);

    // Real time after which a request that should have answered is taken for stuck.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly string[] Tenants = [SampleHost.RocketSkates, SampleHost.TunnelPainting, SampleHost.TalentAcquisition];

    [Fact]
    public async Task WithAnEarlierSnapshot_ARequestWaitsForAReadOnlyForTheBudget_AndAnswersFromTheSnapshotAsItIs()
    {
        await using var host = await SampleHost.StartAsync();
        var before = await host.TenantAsync(SampleHost.RocketSkates);
        ChangeTheMotto(host);

        host.Advance(IdleConfiguration);
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);
        var caller = host.TenantsAsync();
        await host.Platform.WaitForHeldAsync(Tenants.Length, TestContext.Current.CancellationToken);

        // Until the budget is over the request waits: a read of a healthy platform is back long before.
        host.Advance(WaitBudget - Moment);
        await Task.Delay(Meanwhile, TestContext.Current.CancellationToken);
        caller.IsCompleted.ShouldBeFalse();

        // Then it answers from the snapshot of the earlier read: the old values, neither stale nor with an error.
        host.Advance(Moment);
        var kept = Tenant(await SoonAsync(caller), SampleHost.RocketSkates);

        MottoOf(kept).ShouldBe(Motto);
        kept.GetProperty("read").GetRawText().ShouldBe(before.GetProperty("read").GetRawText());
        Read(kept, "stale").GetBoolean().ShouldBeFalse();
        Read(kept, "error").ValueKind.ShouldBe(JsonValueKind.Null);

        // The reads go on, one per key. A request that comes now finds them older than the budget and does not wait.
        var meanwhile = await SoonAsync(host.TenantAsync(SampleHost.RocketSkates));

        MottoOf(meanwhile).ShouldBe(Motto);
        host.Platform.Held.ShouldBe(Tenants.Length);
        ReadsOf(host).ShouldBe([1, 1, 1]);

        // What they read is there for the next request, which reads nothing itself.
        await EndReadsAsync(host);
        var fresh = await host.TenantAsync(SampleHost.RocketSkates);

        MottoOf(fresh).ShouldBe(NewMotto);
        Read(fresh, "readAt").GetString().ShouldBe("2026-12-01T10:00:32Z");
        Read(fresh, "stale").GetBoolean().ShouldBeFalse();
        ReadsOf(host).ShouldBe([2, 2, 2]);
    }

    // The wait marks nothing: stale and the error come from a read that failed, also when it fails with nobody
    // waiting for it. The log has it once per key, as for a read that a request waited for.
    [Fact]
    public async Task AReadThatFailsAfterTheBudget_MarksTheSnapshotStale_AndIsInTheLogOnce()
    {
        await using var host = await SampleHost.StartAsync();
        var good = await host.TenantAsync(SampleHost.RocketSkates);

        host.Advance(IdleConfiguration);
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);
        var caller = host.TenantsAsync();
        await host.Platform.WaitForHeldAsync(Tenants.Length, TestContext.Current.CancellationToken);
        host.Advance(WaitBudget);

        Read(Tenant(await SoonAsync(caller), SampleHost.RocketSkates), "stale").GetBoolean().ShouldBeFalse();
        host.Logs.Of(LogLevel.Warning, OwnLogs).ShouldBeEmpty();

        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ResolvedRoute);
        await EndReadsAsync(host);

        for (var request = 0; request < 3; request++)
        {
            var stale = await host.TenantAsync(SampleHost.RocketSkates);

            Read(stale, "stale").GetBoolean().ShouldBeTrue();
            Read(stale, "error").GetRawText().ShouldBe($$"""{"code":"PlatformUnavailable","message":"{{PlatformFailure.Unavailable.Message}}"}""");
            Read(stale, "readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
            JsonValues.AreEqual(stale.GetProperty("settings"), good.GetProperty("settings")).ShouldBeTrue();
        }

        // The failed read is the read of its interval: the three requests after it read nothing.
        ReadsOf(host).ShouldBe([2, 2, 2]);

        var warnings = host.Logs.Of(LogLevel.Warning, OwnLogs);
        warnings.Count.ShouldBe(Tenants.Length);
        Tenants.ShouldAllBe(key => warnings.Count(line => line.Message.Contains(key, StringComparison.Ordinal)) == 1);
        warnings.ShouldAllBe(line => line.Exception != null);
    }

    [Fact]
    public async Task WithoutAnEarlierSnapshot_ARequestWaitsForTheRead_HoweverLongItTakes()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);

        var caller = host.TenantsAsync();
        await host.Platform.WaitForHeldAsync(Tenants.Length, TestContext.Current.CancellationToken);

        host.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(Meanwhile, TestContext.Current.CancellationToken);
        caller.IsCompleted.ShouldBeFalse();

        host.Platform.Release();
        var tenants = await caller;

        tenants.ShouldAllBe(tenant => JsonValues.Has(tenant, "settings"));
        tenants.ShouldAllBe(tenant => Read(tenant, "readAt").GetString() == "2026-12-01T10:01:00Z");
    }

    // A failure is nothing to answer from: the tenant whose reads only failed has no snapshot, so the request waits
    // for its read, while the other two tenants could have answered.
    [Fact]
    public async Task ATenantWhoseReadsOnlyFailed_HasNoSnapshot_SoARequestWaitsForItsRead()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Fail(500, "InternalError", (route, key) => route == FakeStoryteller.ResolvedRoute && key == SampleHost.RocketSkates);
        JsonValues.Has(await host.TenantAsync(SampleHost.RocketSkates), "settings").ShouldBeFalse();
        host.Platform.Recover();

        host.Advance(IdleConfiguration);
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);
        var caller = host.TenantsAsync();
        await host.Platform.WaitForHeldAsync(Tenants.Length, TestContext.Current.CancellationToken);

        host.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(Meanwhile, TestContext.Current.CancellationToken);
        caller.IsCompleted.ShouldBeFalse();

        host.Platform.Release();
        var tenant = Tenant(await caller, SampleHost.RocketSkates);

        MottoOf(tenant).ShouldBe(Motto);
        Read(tenant, "error").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task WithAnEarlierList_ARequestWaitsForTheDirectoryOnlyForTheBudget_AndAnswersFromTheList()
    {
        await using var host = await SampleHost.StartAsync();
        var directory = Directory(host);
        var first = await directory.GetAsync(TestContext.Current.CancellationToken);
        host.Stage.PatchAnnotation(SampleHost.RocketSkates, new JObject { ["IsDisabled"] = true });

        host.Advance(IdleTenants);
        host.Platform.Hold(FakeStoryteller.ListRoute);
        var caller = directory.GetAsync(TestContext.Current.CancellationToken);
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);

        host.Advance(WaitBudget - Moment);
        await Task.Delay(Meanwhile, TestContext.Current.CancellationToken);
        caller.IsCompleted.ShouldBeFalse();

        // The list of the earlier read, as it is.
        host.Advance(Moment);
        (await SoonAsync(caller)).ShouldBeSameAs(first);

        // One read goes on, and a request that comes now does not wait for it.
        (await SoonAsync(directory.GetAsync(TestContext.Current.CancellationToken))).ShouldBeSameAs(first);
        (await SoonAsync(host.TenantAsync(SampleHost.RocketSkates))).GetProperty("status").GetString().ShouldBe("Active");
        host.Platform.Held.ShouldBe(1);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        // What it read is there for the next request.
        await EndReadsAsync(host);
        var fresh = await directory.GetAsync(TestContext.Current.CancellationToken);

        fresh.ShouldNotBeSameAs(first);
        fresh.Find(SampleHost.RocketSkates)!.IsDisabled.ShouldBeTrue();
        fresh.ReadAt.ShouldBe(ExhibitStage.BaselineNow + IdleTenants + WaitBudget);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
    }

    [Fact]
    public async Task WithoutAnEarlierList_ARequestWaitsForTheDirectory_HoweverLongItTakes()
    {
        await using var host = await SampleHost.StartAsync();
        host.Platform.Hold(FakeStoryteller.ListRoute);

        var caller = host.GetAsync("/api/tenants");
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);

        host.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(Meanwhile, TestContext.Current.CancellationToken);
        caller.IsCompleted.ShouldBeFalse();

        host.Platform.Release();
        var answer = await caller;

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("tenants").GetArrayLength().ShouldBe(Tenants.Length);
    }

    [Fact]
    public async Task ADirectoryReadThatFailsAfterTheBudget_KeepsTheList_AndIsInTheLogOnce()
    {
        await using var host = await SampleHost.StartAsync();
        var directory = Directory(host);
        var first = await directory.GetAsync(TestContext.Current.CancellationToken);

        host.Advance(IdleTenants);
        host.Platform.Hold(FakeStoryteller.ListRoute);
        var caller = directory.GetAsync(TestContext.Current.CancellationToken);
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        host.Advance(WaitBudget);

        (await SoonAsync(caller)).ShouldBeSameAs(first);
        host.Logs.Of(LogLevel.Warning, OwnLogs).ShouldBeEmpty();

        host.Platform.Fail(500, "InternalError", (route, _) => route == FakeStoryteller.ListRoute);
        await EndReadsAsync(host);

        for (var request = 0; request < 3; request++)
        {
            (await directory.GetAsync(TestContext.Current.CancellationToken)).ShouldBeSameAs(first);
        }

        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(2);
        host.Logs.Of(LogLevel.Warning, OwnLogs).ShouldHaveSingleItem().Message.ShouldStartWith("The tenants of rst.crm cannot be read");

        // The failed read is the read of its interval, counted from its start: the next one is due 54 seconds after
        // it, and the clock stands two seconds after it now.
        host.Platform.Recover();
        host.Advance(TimeSpan.FromSeconds(52) - Moment);
        (await directory.GetAsync(TestContext.Current.CancellationToken)).ShouldBeSameAs(first);

        host.Advance(Moment);
        (await directory.GetAsync(TestContext.Current.CancellationToken)).ShouldNotBeSameAs(first);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(3);
    }

    // The whole platform is away while the list and the configurations are all due. The request waits for the list
    // and then for the configurations, each for its budget, and not for the retries of either.
    [Fact]
    public async Task APlatformThatDoesNotAnswer_HoldsARequestForItsBudgets_AndIsAnsweredFromWhatTheApplicationHas()
    {
        await using var host = await SampleHost.StartAsync();
        var before = await host.GetAsync("/api/tenants");
        ChangeTheMotto(host);

        host.Advance(IdleTenants);
        var answer = await AskAPlatformThatHoldsEverythingAsync(host);

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("tenants").GetRawText().ShouldBe(before.Json.GetProperty("tenants").GetRawText());
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:01:04Z");

        // From now on every read in flight is older than its budget, so the application answers at once: the tenants,
        // one configuration, the application itself and an action.
        var session = Guid.NewGuid();

        (await SoonAsync(host.GetAsync("/api/tenants"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SoonAsync(host.GetAsync("/api/app"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SoonAsync(host.GetAsync($"/api/tenants/{SampleHost.RocketSkates}/configuration"))).Json.GetProperty("stale").GetBoolean().ShouldBeFalse();
        (await SoonAsync(host.PostAsync($"/api/tenants/{SampleHost.RocketSkates}/things", new { thing = SampleApp.Anvil }, session))).Status.ShouldBe(HttpStatusCode.OK);

        // The platform is back, and what the reads bring is there for the next request.
        await EndReadsAsync(host);
        MottoOf(await host.TenantAsync(SampleHost.RocketSkates)).ShouldBe(NewMotto);
    }

    // A read of a platform that is away takes longer than the live interval, so its key is due again while it is still
    // in flight. It stays the only read of the key: the next one starts when it has ended.
    [Fact]
    public async Task AReadThatTakesLongerThanItsInterval_StaysTheOnlyOneInFlightForItsKey()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");
        await host.TenantsAsync();

        host.Advance(TimeSpan.FromSeconds(3));
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);
        var first = host.TenantsAsync();
        await host.Platform.WaitForHeldAsync(Tenants.Length, TestContext.Current.CancellationToken);

        // Three more polls, an interval apart, each answered from the snapshots without a read of its own.
        for (var poll = 0; poll < 3; poll++)
        {
            host.Advance(TimeSpan.FromSeconds(3));
            await SoonAsync(host.TenantsAsync());

            host.Platform.Held.ShouldBe(Tenants.Length);
        }

        await SoonAsync(first);
        ReadsOf(host).ShouldBe([1, 1, 1]);

        // The long read ended. Its interval counted from its start, so the next request reads again.
        await EndReadsAsync(host);
        await host.TenantsAsync();

        ReadsOf(host).ShouldBe([3, 3, 3]);
    }

    [Fact]
    public async Task AListThatTakesLongerThanItsInterval_StaysTheOnlyOneInFlight()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");
        var directory = Directory(host);
        var list = await directory.GetAsync(TestContext.Current.CancellationToken);

        host.Advance(TimeSpan.FromSeconds(5));
        host.Platform.Hold(FakeStoryteller.ListRoute);
        var first = directory.GetAsync(TestContext.Current.CancellationToken);
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);

        for (var poll = 0; poll < 3; poll++)
        {
            host.Advance(TimeSpan.FromSeconds(5));
            (await SoonAsync(directory.GetAsync(TestContext.Current.CancellationToken))).ShouldBeSameAs(list);

            host.Platform.Held.ShouldBe(1);
        }

        (await SoonAsync(first)).ShouldBeSameAs(list);
        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(1);

        await EndReadsAsync(host);
        (await directory.GetAsync(TestContext.Current.CancellationToken)).ShouldNotBeSameAs(list);

        host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(3);
    }

    // A read that fails while nobody waits for it must not end as a task whose failure nobody looked at.
    [Fact]
    public async Task ReadsThatFailWithNobodyWaiting_LeaveNoFailureUnobserved()
    {
        var unobserved = new ConcurrentQueue<AggregateException>();

        void Record(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            unobserved.Enqueue(args.Exception);
        }

        TaskScheduler.UnobservedTaskException += Record;

        try
        {
            await FailWithNobodyWaitingAsync();

            // A task says that nobody looked at its failure when the collector finalizes it.
            for (var round = 0; round < 3; round++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Record;
        }

        // Only what came through the reads of the application: other tests run beside this one.
        unobserved
            .Select(exception => exception.ToString())
            .Where(text => text.Contains(nameof(ConfigurationSnapshots), StringComparison.Ordinal)
                || text.Contains(nameof(TenantDirectory), StringComparison.Ordinal)
                || text.Contains(nameof(ReadPace), StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    // The wait ends at a moment of the clock, the start of the read plus the budget, whenever the request came.
    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(1999)]
    public async Task ARequest_WaitsUntilTheReadIsAsOldAsTheBudget(int ageOfTheRead)
    {
        var clock = new FakeTimeProvider(ExhibitStage.BaselineNow);
        var read = new TaskCompletionSource();
        clock.Advance(TimeSpan.FromMilliseconds(ageOfTheRead));

        var waiting = ReadPace.WaitAsync(read.Task, ExhibitStage.BaselineNow + WaitBudget, clock, TestContext.Current.CancellationToken);

        clock.Advance(WaitBudget - TimeSpan.FromMilliseconds(ageOfTheRead) - Moment);
        waiting.IsCompleted.ShouldBeFalse();

        // The budget ends the wait without a failure, and the read goes on.
        clock.Advance(Moment);
        await SoonAsync(waiting);

        read.Task.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task AReadOlderThanTheBudget_IsNotWaitedFor_AndWithoutABudgetTheWaitIsForTheRead()
    {
        var clock = new FakeTimeProvider(ExhibitStage.BaselineNow);
        var read = new TaskCompletionSource();

        clock.Advance(WaitBudget);
        await SoonAsync(ReadPace.WaitAsync(read.Task, ExhibitStage.BaselineNow + WaitBudget, clock, TestContext.Current.CancellationToken));
        await SoonAsync(ReadPace.WaitAsync(read.Task, ExhibitStage.BaselineNow, clock, TestContext.Current.CancellationToken));

        var patient = ReadPace.WaitAsync(read.Task, until: null, clock, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromHours(1));
        patient.IsCompleted.ShouldBeFalse();

        read.SetResult();
        await patient;
    }

    [Fact]
    public async Task ACallersToken_EndsItsOwnWaitOnly()
    {
        var clock = new FakeTimeProvider(ExhibitStage.BaselineNow);
        var read = new TaskCompletionSource();
        using var gone = new CancellationTokenSource();

        var waiting = ReadPace.WaitAsync(read.Task, ExhibitStage.BaselineNow + WaitBudget, clock, gone.Token);
        var patient = ReadPace.WaitAsync(read.Task, until: null, clock, gone.Token);
        await gone.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => waiting);
        await Should.ThrowAsync<OperationCanceledException>(() => patient);
        read.Task.IsCompleted.ShouldBeFalse();
    }

    // An answer that the budget should have let go by now. The wait is in real time, so a request that still waits
    // for its read fails the test instead of holding it.
    private static Task<T> SoonAsync<T>(Task<T> answer)
    {
        return answer.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    private static Task SoonAsync(Task wait)
    {
        return wait.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    private static TenantDirectory Directory(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<TenantDirectory>();
    }

    private static ConfigurationSnapshots Snapshots(ExhibitionAppHost host)
    {
        return host.Services.GetRequiredService<ConfigurationSnapshots>();
    }

    private static JsonElement Tenant(IReadOnlyList<JsonElement> tenants, string key)
    {
        return tenants.Single(tenant => tenant.GetProperty("key").GetString() == key);
    }

    private static JsonElement Read(JsonElement tenant, string member)
    {
        return tenant.GetProperty("read").GetProperty(member);
    }

    private static string? MottoOf(JsonElement tenant)
    {
        return tenant.GetProperty("settings").GetProperty("motto").GetString();
    }

    private static int[] ReadsOf(ExhibitionAppHost host)
    {
        return [.. Tenants.Select(key => host.Platform.Count(FakeStoryteller.ResolvedRoute, key))];
    }

    // A change on the Company that every tenant of Acme inherits, so a read after it differs from a read before.
    private static void ChangeTheMotto(ExhibitionAppHost host)
    {
        host.Stage.PatchConfiguration("sbt.acme", new JArray(new JObject { ["op"] = "replace", ["path"] = "/company/motto", ["value"] = NewMotto }));
    }

    // Lets the held reads go and waits for their end. The task of a read never fails, however the read ended.
    private static async Task EndReadsAsync(ExhibitionAppHost host)
    {
        var snapshots = Snapshots(host);
        var readings = Tenants.Select(snapshots.ReadingOf).Append(Directory(host).Reading).ToList();

        host.Platform.Release();
        await Task.WhenAll(readings);

        readings.ShouldAllBe(reading => reading.IsCompletedSuccessfully);
    }

    // GET /api/tenants while the platform holds every answer, and the list and the configurations are all due: the
    // request waits for the list, then for the configurations, each for its budget. The reads stay held.
    private static async Task<HostAnswer> AskAPlatformThatHoldsEverythingAsync(ExhibitionAppHost host)
    {
        var snapshots = Snapshots(host);

        host.Platform.Hold();
        var caller = host.GetAsync("/api/tenants");

        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        host.Advance(WaitBudget);

        // The request has the list and has started the three reads, each with a budget of its own.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(Patience);

        while (Tenants.Any(key => snapshots.ReadingOf(key).IsCompleted))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), patience.Token);
        }

        host.Advance(WaitBudget);
        return await SoonAsync(caller);
    }

    private static async Task FailWithNobodyWaitingAsync()
    {
        await using var host = await SampleHost.StartAsync();
        await host.TenantsAsync();

        host.Advance(IdleTenants);
        (await AskAPlatformThatHoldsEverythingAsync(host)).Status.ShouldBe(HttpStatusCode.OK);

        host.Platform.FailEverything();
        await EndReadsAsync(host);

        (await host.TenantsAsync()).ShouldAllBe(tenant => Read(tenant, "stale").GetBoolean());
        host.Logs.Of(LogLevel.Warning, OwnLogs).Count.ShouldBe(Tenants.Length + 1);
    }
}
