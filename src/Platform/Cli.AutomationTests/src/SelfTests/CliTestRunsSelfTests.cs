using System.Linq.Expressions;
using _42.Platform.Cli.Automation.Running;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// CliTest's own way of a finished run, without a process or a scope: observed (RunObserver) and recorded at once in every
// profile, neither while the run is unrecorded (a sign-in a run needs), and of EventuallyAsync's reads only the last
// observed while each is recorded. A probe derived from CliTest stands in for the output model and the terminal.
[Category(CliCategories.SelfTest)]
public sealed class CliTestRunsSelfTests
{
    [Test]
    public async Task ARun_IsObserved_ThenRecorded()
    {
        var probe = new Probe();

        probe.Finish("sform story get rst.a");

        await Assert.That(probe.Log).IsEqualTo("observed sform story get rst.a | recorded sform story get rst.a");
    }

    // CliTest has a Verify of its own for a check that throws; one to await must not take it, or nobody would await it.
    [Test]
    public async Task Verify_TakesACheckToAwait_AsAFunctionOfATask()
    {
        var call = (MethodCallExpression)new Probe().VerifyAsyncCheck().Body;

        await Assert.That(call.Method.GetParameters()[1].ParameterType).IsEqualTo(typeof(Func<Task>));
    }

    [Test]
    public async Task ARunWhileUnrecorded_IsNeitherObservedNorRecorded()
    {
        var probe = new Probe();

        await probe.RunUnrecordedAsync(() =>
        {
            probe.Finish("sform account login");
            return Task.FromResult(0);
        });
        probe.Finish("sform story get rst.a");

        await Assert.That(probe.Log).IsEqualTo("observed sform story get rst.a | recorded sform story get rst.a");
    }

    // A read that needs a sign-in first, as Sform's would: the sign-in is in neither, the reads in the recording at once,
    // and only the last read in the output model, when the poll ends.
    [Test]
    public async Task APoll_IsRecordedReadByRead_AndObservedByItsLastRead()
    {
        var probe = new Probe();
        var reads = 0;

        var last = await probe.PollAsync(
            async () =>
            {
                reads++;
                if (reads == 1)
                {
                    await probe.RunUnrecordedAsync(() =>
                    {
                        probe.Finish("sform account login");
                        return Task.FromResult(0);
                    });
                }

                return probe.Finish($"sform story get rst.a #{reads}");
            },
            _ => reads == 3);

        await Assert.That(last.CommandLine).IsEqualTo("sform story get rst.a #3");
        await Assert.That(probe.Log).IsEqualTo("recorded sform story get rst.a #1 | recorded sform story get rst.a #2 | recorded sform story get rst.a #3 | observed sform story get rst.a #3");
    }

    // A CliTest without a scope: what it would observe and record goes into one log, in order. It has no test, so TUnit
    // runs none of its hooks.
    private sealed class Probe : CliTest
    {
        private readonly List<string> log = [];

        public string Log
        {
            get
            {
                lock (log)
                {
                    return string.Join(" | ", log);
                }
            }
        }

        // A run of the command line that finished, as the runner hands it over (SformRunnerOptions.Finished).
        public SformResult Finish(string commandLine)
        {
            var result = new SformResult([], commandLine, 0, string.Empty, string.Empty, [], TimeSpan.Zero, isTerminal: false, "work", "home");
            OnFinished(result);
            return result;
        }

        // The call as an expression, which is bound like code and runs nothing.
        public Expression<Func<Task>> VerifyAsyncCheck()
        {
            return () => Verify("the list has 3 annotations", () => Task.CompletedTask);
        }

        public Task<T> RunUnrecordedAsync<T>(Func<Task<T>> action)
        {
            return UnrecordedAsync(action);
        }

        public Task<T> PollAsync<T>(Func<Task<T>> read, Func<T, bool> passes)
        {
            return EventuallyAsync(read, passes, TimeSpan.FromMinutes(1), TimeSpan.Zero);
        }

        private protected override void ObserveRun(SformResult result)
        {
            Add($"observed {result.CommandLine}");
        }

        private protected override void Record(SformResult result)
        {
            Add($"recorded {result.CommandLine}");
        }

        private void Add(string entry)
        {
            lock (log)
            {
                log.Add(entry);
            }
        }
    }
}
