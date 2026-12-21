namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class ChainedCrumbs(IChainedCrumbsExecutor executor)
{
    [Crumb]
    public Task<string> First() => executor.Second();

    [Crumb]
    public Task<string> Second() => Task.FromResult("from second");
}
