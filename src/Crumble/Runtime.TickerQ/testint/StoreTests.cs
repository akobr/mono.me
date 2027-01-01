using _42.Crumble.SourceGenerator.Shared.UnitTests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
public sealed class StoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"crumble-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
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

    private static async Task<int> CountJobs(Application application)
    {
        var store = application.Get<ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity>>();
        return (await store.GetTimeTickers(null, CancellationToken.None)).Length;
    }

    private Application CreateApplication(Action<IServiceCollection> configure)
    {
        var connection = $"Data Source={_path};Default Timeout=30";

        using (var context = new TickerQDbContext(new DbContextOptionsBuilder<TickerQDbContext>().UseSqlite(connection).Options))
        {
            context.Database.EnsureCreated();
        }

        return new Application(
            services => configure(services.AddSingleton<WorkLog>()),
            jobs => jobs.AddOperationalStore(store => store.UseTickerQDbContext<TickerQDbContext>(options => options.UseSqlite(connection))));
    }

    /// <summary>Starts a crumb before the application has started.</summary>
    private sealed class Starter(IFlowClient flow) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => flow.StartCrumbAsync(SharedKeys.EventCrumbs.Filed, "in/a.json");
    }
}
