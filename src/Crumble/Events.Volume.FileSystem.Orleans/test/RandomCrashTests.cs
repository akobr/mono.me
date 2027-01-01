using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>Silos that crash between two pages, and a storage that fails now and then.</summary>
public class RandomCrashTests
{
    private const int Runs = 5;

    public static TheoryData<int> Seeds => [.. Enumerable.Range(0, 20)];

    /// <summary>A start twice can happen after a crash. A start that is lost, or one for a file that was always there, cannot.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Crashes_and_a_storage_that_fails_lose_nothing(int seed)
    {
        for (var run = 0; run < Runs; run++)
        {
            var random = new Random((seed * 1_000) + run);
            var polling = new TestPolling(On("in/**"));
            polling.Settings.PageSize = random.Next(1, 8);
            polling.Folder.Write("full");
            Array.ForEach(["in/old/1", "in/old/2", "in/old/a/3"], name => polling.Folder.Write(name));
            var isFailing = true;
            var created = new List<string>();
            polling.OnWrite = () => isFailing && random.Next(4) == 0 ? throw new TimeoutException() : Task.CompletedTask;

            while (polling.Stored.Parts is not { Length: > 0 })
            {
                await CrashAsync(() => polling.StartAsync());
            }

            for (var step = 0; step < 30; step++)
            {
                for (var count = random.Next(3); count > 0; count--)
                {
                    var name = $"in/{random.Next(3)}/{created.Count}";
                    polling.Folder.MoveIn(name, TimeSpan.FromSeconds(random.Next(1_000)));
                    created.Add("crumb " + name);
                }

                polling.Pass(TimeSpan.FromSeconds(random.Next(120)));
                await CrashAsync(() => polling.TickAsync());
            }

            isFailing = false;
            await polling.PassAndSweepAsync();
            await polling.PassAndSweepAsync();
            polling.Started.Distinct().ShouldBe(created, ignoreOrder: true, $"run {run}");
            polling.Calls.Clear();
            await polling.PassAndSweepAsync();
            polling.Calls.ShouldBeEmpty();

            async Task CrashAsync(Func<Task> begin)
            {
                try
                {
                    await begin();

                    while (polling.HasNextTurn && random.Next(10) > 0)
                    {
                        await polling.TurnAsync();
                    }
                }
                catch (TimeoutException)
                {
                    // the first start tells its silo that the storage fails
                }

                if (polling.HasNextTurn || random.Next(5) == 0)
                {
                    polling.Restart(On("in/**"));
                }
            }
        }
    }
}
