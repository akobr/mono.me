using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs that are called by the names of their methods, from here and from <see cref="FlowClientTests"/>.</summary>
public class DelegateCrumbs(
    IFlowClient flow,
    ICrumbExecutionContextProvider contextProvider)
{
    private static readonly ConcurrentQueue<string> AllNotes = new();

    public static IEnumerable<string> NotesOf(string contextKey) => AllNotes.Where(note => note.StartsWith(contextKey, StringComparison.Ordinal));

    /// <summary>Calls the crumbs of this class in each form, and gives the outputs and the ids of the started ones.</summary>
    [Crumb]
    public async Task<string[]> CallEachForm()
    {
        await flow.ExecuteCrumbAsync(Note);
        await flow.ExecuteCrumbAsync(NoteInput, "a");
        var started = new StartedCrumbs(flow, contextProvider);

        return
        [
            await flow.ExecuteCrumbAsync<string>(Read),
            await flow.ExecuteCrumbAsync<string, string>(this.ReadInput, "b"),
            await flow.StartCrumbAsync(started.Report),
            await flow.StartCrumbAsync(started.ReportWithOutput, "c"),
        ];
    }

    [Crumb]
    public void Note() => AllNotes.Enqueue($"{contextProvider.ContextKey}: ran");

    [Crumb]
    public Task NoteInput(string input)
    {
        AllNotes.Enqueue($"{contextProvider.ContextKey}: ran with {input}");
        return Task.CompletedTask;
    }

    [Crumb]
    public string Read() => $"{contextProvider.ContextKey}: read";

    [Crumb]
    public ValueTask<string> ReadInput(string input) => ValueTask.FromResult($"{contextProvider.ContextKey}: read {input}");
}
