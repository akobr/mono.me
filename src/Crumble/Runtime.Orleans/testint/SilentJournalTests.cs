using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class SilentJournalTests(SilentJournalClusterFixture fixture) : IClassFixture<SilentJournalClusterFixture>
{
    [Fact]
    public async Task A_journal_that_does_not_answer_holds_a_queue_of_calls_only_once()
    {
        const int calls = 10;
        var flow = fixture.Cluster.ServiceProvider.GetRequiredService<IFlowClient>();
        var gate = Guid.NewGuid().ToString();
        StartedCrumbs.Open(gate);

        // the crumb runs one at a time, so if each run waited for the journal, the last call would wait for all of them
        var queue = Enumerable.Range(0, calls).Select(_ => flow.ExecuteCrumbAsync(CrumbKeys.StartedCrumbs.ReportAloneBehind, gate));

        await Task.WhenAll(queue).WaitAsync(SilentJournalClusterFixture.JournalTimeout * (calls / 2), TestContext.Current.CancellationToken);
    }
}
