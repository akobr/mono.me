namespace _42.Platform.Cli.AutomationTests.Running;

// Decides which finished runs of a test go into its output model: of runs that repeat one another, only the last.
//   - A run that finishes outside OnlyLastAsync is observed at once.
//   - Inside it, the runs of the flow are kept back until the action ends. The action calls again before each repetition
//     (the next read of a poll, the run after a renewed session), which forgets the runs kept so far; what is left is
//     observed when the action ends, also when it throws.
//   - The runs are kept per flow in an AsyncLocal: the runner starts a process in the flow of its caller, so concurrent
//     commands of a test do not mix. A nested call hands what it kept to the outer one, and a run that finishes after its
//     call ended (a process the action started and left running) goes to the outer one, or is observed at once.
// Thread-safe; observe is never called under a lock.
public sealed class RunObserver(Action<SformResult> observe)
{
    private readonly AsyncLocal<Frame?> current = new();

    // A finished run: observed at once, or kept back while its flow is inside OnlyLastAsync.
    public void Finished(SformResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Deliver(current.Value, [result]);
    }

    // Runs the action, which calls again before each repetition: that forgets the runs so far. The rest is observed when
    // the action ends, also when it throws. Nested calls hand their rest to the outer one.
    public async Task<T> OnlyLastAsync<T>(Func<Action, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        // The value is the flow's own: the caller's flow keeps its frame when this method returns.
        var outer = current.Value;
        var frame = new Frame(outer);
        current.Value = frame;
        try
        {
            return await action(frame.Forget);
        }
        finally
        {
            Deliver(outer, frame.End());
        }
    }

    // To the innermost frame of the chain that has not ended, else to the output model.
    private void Deliver(Frame? frame, IReadOnlyList<SformResult> results)
    {
        if (results.Count == 0)
        {
            return;
        }

        for (var target = frame; target is not null; target = target.Outer)
        {
            if (target.TryKeep(results))
            {
                return;
            }
        }

        foreach (var result in results)
        {
            observe(result);
        }
    }

    // The runs one OnlyLastAsync keeps back, until it ends.
    private sealed class Frame(Frame? outer)
    {
        private readonly List<SformResult> kept = [];
        private bool ended;

        public Frame? Outer { get; } = outer;

        public bool TryKeep(IReadOnlyList<SformResult> results)
        {
            lock (kept)
            {
                if (ended)
                {
                    return false;
                }

                kept.AddRange(results);
                return true;
            }
        }

        public void Forget()
        {
            lock (kept)
            {
                kept.Clear();
            }
        }

        // Ends the frame; returns what it kept.
        public IReadOnlyList<SformResult> End()
        {
            lock (kept)
            {
                ended = true;
                var rest = kept.ToArray();
                kept.Clear();
                return rest;
            }
        }
    }
}
