using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using _42.Crumble.SourceGenerator.Shared.UnitTests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TickerQ.EntityFrameworkCore.Customizer;
using TickerQ.EntityFrameworkCore.DbContextFactory;
using TickerQ.EntityFrameworkCore.DependencyInjection;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces;
using Xunit;
using SharedKeys = _42.Crumble.SourceGenerator.Shared.UnitTests.CrumbKeys;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>An application whose TickerQ keeps its jobs in a database.</summary>
public sealed class StoreTests : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"crumble-{Guid.NewGuid():N}.db");

    /// <summary>TickerQ does not wait for its workers, so one can have the file open for a moment. Windows does not delete it then.</summary>
    public async ValueTask DisposeAsync()
    {
        for (var attempts = 1; File.Exists(_path); attempts++)
        {
            SqliteConnection.ClearAllPools();

            try
            {
                File.Delete(_path);
            }
            catch (IOException) when (attempts < 100)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }
        }
    }

    [Fact]
    public async Task A_crumb_that_runs_when_the_application_has_started_runs_once()
    {
        // TickerQ releases the jobs of its machine then, also those that run, and starts them again
        await using var application = CreateApplication(static services => services.AddHostedService<Starter>());
        var checkpoint = application.Checkpoint;
        (await checkpoint.NextArrival()).ShouldBe("in/a.json");

        await Task.Delay(TimeSpan.FromSeconds(3));
        checkpoint.MoreArrivals.ShouldBe(0);

        checkpoint.Open();
        await checkpoint.NextReport();
        await application.StopAsync();
        (await CountJobs(application)).ShouldBe(0);
    }

    [Fact]
    public async Task Calls_run_and_leave_no_job()
    {
        await using var application = CreateApplication(static _ => { });
        var crumbs = application.Get<ISynchronizedCrumbsExecutor>();

        await crumbs.CallMany();
        await application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, 5);
        await application.StopAsync();

        application.Get<WorkLog>().Done.ShouldBe([0, 1, 2, 3, 4, 5]);
        (await CountJobs(application)).ShouldBe(0);
    }

    [Fact]
    public async Task The_trace_of_a_caller_has_no_command_for_the_job_of_another_one()
    {
        var commands = new CommandLog();
        await using var application = CreateApplication(static _ => { }, commands);
        var jobs = new Dictionary<ActivityTraceId, string>();

        foreach (var number in Enumerable.Range(0, 50))
        {
            using var activity = new Activity("caller").Start();
            jobs.Add(activity.TraceId, await application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.WorkAtOnce, number));
        }

        await application.StopAsync();

        var traced = commands.Entries.Where(entry => jobs.ContainsKey(entry.Trace)).ToList();
        traced.Count.ShouldBeGreaterThanOrEqualTo(jobs.Count);
        traced.Where(entry => jobs.Any(job => job.Key != entry.Trace && entry.Parameters.Contains(job.Value, StringComparison.OrdinalIgnoreCase))).ShouldBeEmpty();
    }

    private static async Task<int> CountJobs(Application application)
    {
        var store = application.Get<ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity>>();
        return (await store.GetTimeTickers(null, CancellationToken.None)).Length;
    }

    private Application CreateApplication(Action<IServiceCollection> configure, params IInterceptor[] interceptors)
    {
        var connection = $"Data Source={_path};Default Timeout=30";

        using (var context = new TickerQDbContext(new DbContextOptionsBuilder<TickerQDbContext>().UseSqlite(connection).Options))
        {
            context.Database.EnsureCreated();
        }

        return new Application(
            services => configure(services.AddSingleton<WorkLog>()),
            jobs => jobs.AddOperationalStore(store => store.UseTickerQDbContext<TickerQDbContext>(options => options.UseSqlite(connection).AddInterceptors(interceptors))));
    }

    /// <summary>Keeps the trace and the parameters of each command.</summary>
    private sealed class CommandLog : DbCommandInterceptor
    {
        public ConcurrentQueue<(ActivityTraceId Trace, string Parameters)> Entries { get; } = new();

        public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
        {
            Entries.Enqueue((Activity.Current?.TraceId ?? default, string.Join(' ', result.Parameters.Cast<DbParameter>().Select(static parameter => parameter.Value))));
            return result;
        }
    }

    /// <summary>Starts a crumb before the application has started.</summary>
    private sealed class Starter(IFlowClient flow) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => flow.StartCrumbAsync(SharedKeys.EventCrumbs.Filed, "in/a.json");
    }
}
