namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>Crumbs that call others in each way and report the context they run under.</summary>
public class ContextCrumbs(
    IContextCrumbsExecutor executor,
    IFlowClient flow,
    ICrumbExecutionContextProvider contextProvider,
    Checkpoint checkpoint)
{
    /// <summary>
    /// Calls <see cref="Change"/> by the executor, by its key and by its method. Gives the three reports, and the one of this
    /// crumb after them.
    /// </summary>
    [Crumb]
    public async Task<ContextReport[]> CallInEachWay()
    {
        var context = contextProvider.GetExecutionContext();
        context.Flags.Add("added by the caller");
        context.Properties["number"] = 2;

        return
        [
            await executor.Change(),
            await flow.ExecuteCrumbAsync<ContextReport>(CrumbKeys.ContextCrumbs.Change),
            await flow.ExecuteCrumbAsync<ContextReport>(Change),
            ContextReport.Of(contextProvider),
        ];
    }

    /// <summary>Reports its context and changes it afterwards.</summary>
    [Crumb]
    public ContextReport Change()
    {
        var report = ContextReport.Of(contextProvider);
        var context = contextProvider.GetExecutionContext();
        context.Flags.Clear();
        context.Flags.Add("added by the called crumb");
        context.Properties["number"] = 3;
        return report;
    }

    /// <summary>Starts <see cref="ReportLater"/> and changes the context before that one looks at its own.</summary>
    [Crumb]
    public async Task<string> StartAndChange()
    {
        var executionId = await flow.StartCrumbAsync(ReportLater);
        var context = contextProvider.GetExecutionContext();
        context.Flags.Add("added after the start");
        context.Properties["number"] = 2;
        checkpoint.Open();
        return executionId;
    }

    [Crumb]
    public async Task ReportLater()
    {
        await checkpoint.Pass("later");
        checkpoint.Report(ContextReport.Of(contextProvider));
    }
}
