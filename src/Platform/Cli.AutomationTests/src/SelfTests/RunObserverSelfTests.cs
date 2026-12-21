using _42.Platform.Cli.AutomationTests.Running;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// Which finished runs of a test go into its output model (RunObserver), without a process: a run outside a repetition at
// once, of a poll and of a renewed session only the last, and the runs of each flow on their own.
[Category(CliCategories.SelfTest)]
public sealed class RunObserverSelfTests
{
    private readonly List<string> observed = [];

    [Test]
    public async Task ARun_IsObservedAtOnce()
    {
        var observer = NewObserver();

        observer.Finished(Run("sform story get rst.a"));

        await Assert.That(observed).IsEquivalentTo(["sform story get rst.a"]);
    }

    [Test]
    public async Task APoll_IsObservedByItsLastRead_WhenItEnds()
    {
        var observer = NewObserver();
        var during = new List<string>();

        var reads = await observer.OnlyLastAsync(async again =>
        {
            for (var read = 1; read <= 3; read++)
            {
                again();
                observer.Finished(Run($"sform story get rst.a #{read}"));
                await Task.Yield();
            }

            during.AddRange(observed);
            return 3;
        });

        await Assert.That(reads).IsEqualTo(3);
        await Assert.That(during).IsEmpty();
        await Assert.That(observed).IsEquivalentTo(["sform story get rst.a #3"]);
    }

    // Sform: the run that the API refused for an expired session, then again() and the run after the new sign-in.
    [Test]
    public async Task TheRefusedRun_IsForgotten()
    {
        var observer = NewObserver();

        await observer.OnlyLastAsync(async again =>
        {
            observer.Finished(Run("sform story get rst.a (refused)"));
            await Task.Yield();
            again();
            observer.Finished(Run("sform story get rst.a"));
            return 0;
        });

        await Assert.That(observed).IsEquivalentTo(["sform story get rst.a"]);
    }

    [Test]
    public async Task APollThatThrows_IsObservedByItsLastRead()
    {
        var observer = NewObserver();

        await Assert.That(async () => await observer.OnlyLastAsync<int>(async again =>
        {
            again();
            observer.Finished(Run("read 1"));
            await Task.Yield();
            again();
            observer.Finished(Run("read 2"));
            throw new InvalidOperationException("the check failed");
        })).Throws<InvalidOperationException>();

        await Assert.That(observed).IsEquivalentTo(["read 2"]);
    }

    // EventuallyAsync around Sform: each read is a call of its own, which hands its rest to the poll; the poll forgets it
    // at its next read.
    [Test]
    public async Task NestedCalls_HandTheirRestToTheOuterOne()
    {
        var observer = NewObserver();
        var afterTheFirstRead = new List<string>();

        await observer.OnlyLastAsync(async again =>
        {
            again();
            await observer.OnlyLastAsync(async inner =>
            {
                observer.Finished(Run("read 1 (refused)"));
                await Task.Yield();
                inner();
                observer.Finished(Run("read 1"));
                return 0;
            });

            afterTheFirstRead.AddRange(observed);
            again();
            return await observer.OnlyLastAsync(async _ =>
            {
                observer.Finished(Run("read 2"));
                await Task.Yield();
                return 0;
            });
        });

        await Assert.That(afterTheFirstRead).IsEmpty();
        await Assert.That(observed).IsEquivalentTo(["read 2"]);
    }

    [Test]
    public async Task NestedCalls_WithoutARepetition_AreObservedAll()
    {
        var observer = NewObserver();

        await observer.OnlyLastAsync(async _ =>
        {
            await observer.OnlyLastAsync(async _ =>
            {
                observer.Finished(Run("first"));
                await Task.Yield();
                return 0;
            });

            return await observer.OnlyLastAsync(async _ =>
            {
                observer.Finished(Run("second"));
                await Task.Yield();
                return 0;
            });
        });

        await Assert.That(observed).IsEquivalentTo(["first", "second"]);
    }

    // Two commands of a test at the same time: the repetition of one does not forget the runs of the other.
    [Test]
    public async Task TwoFlowsAtTheSameTime_KeepTheirOwnRuns()
    {
        var observer = NewObserver();
        var firstRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRepeated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = observer.OnlyLastAsync(async _ =>
        {
            observer.Finished(Run("first"));
            firstRan.SetResult();
            await secondRepeated.Task;
            return 1;
        });
        var second = observer.OnlyLastAsync(async again =>
        {
            await firstRan.Task;
            observer.Finished(Run("second (repeated)"));
            again();
            observer.Finished(Run("second"));
            secondRepeated.SetResult();
            return 2;
        });

        await Task.WhenAll(first, second);

        await Assert.That(observed).IsEquivalentTo(["first", "second"]);
    }

    // A process the poll started and left running: its run finishes in the poll's flow after the poll ended.
    [Test]
    public async Task ARunThatEndsAfterItsPoll_IsObservedAtOnce()
    {
        var observer = NewObserver();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? late = null;

        await observer.OnlyLastAsync(async _ =>
        {
            late = Task.Run(async () =>
            {
                await release.Task;
                observer.Finished(Run("late"));
            });
            observer.Finished(Run("read"));
            await Task.Yield();
            return 0;
        });

        var beforeTheEnd = observed.ToArray();
        release.SetResult();
        await late!;

        await Assert.That(beforeTheEnd).IsEquivalentTo(["read"]);
        await Assert.That(observed).IsEquivalentTo(["read", "late"]);
    }

    [Test]
    public async Task ARunThatEndsAfterItsPoll_GoesToTheOuterOne()
    {
        var observer = NewObserver();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var whileTheOuterRuns = new List<string>();

        await observer.OnlyLastAsync(async _ =>
        {
            Task? late = null;
            await observer.OnlyLastAsync(async again =>
            {
                late = Task.Run(async () =>
                {
                    await release.Task;
                    observer.Finished(Run("late"));
                });
                await Task.Yield();
                again();
                return 0;
            });

            release.SetResult();
            await late!;
            whileTheOuterRuns.AddRange(observed);
            return 0;
        });

        await Assert.That(whileTheOuterRuns).IsEmpty();
        await Assert.That(observed).IsEquivalentTo(["late"]);
    }

    private static SformResult Run(string commandLine)
    {
        return new SformResult([], commandLine, 0, string.Empty, string.Empty, [], TimeSpan.Zero, isTerminal: false, "work", "home");
    }

    // An observer whose output model is the list observed, by command line.
    private RunObserver NewObserver()
    {
        return new RunObserver(result =>
        {
            lock (observed)
            {
                observed.Add(result.CommandLine);
            }
        });
    }
}
