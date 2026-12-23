using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Orleans drops an ordinary call that waits longer than the response timeout for its turn. A start must stay.</summary>
public class QueuedStartTests(ImpatientClusterFixture fixture) : IClassFixture<ImpatientClusterFixture>
{
    [Fact]
    public async Task A_start_that_waits_longer_than_the_response_timeout_still_runs()
    {
        var flow = fixture.Cluster.ServiceProvider.GetRequiredService<IFlowClient>();
        var gate = Guid.NewGuid().ToString();
        var running = await flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportAloneBehind, gate);
        await StartedCrumbs.ArrivalAt(gate);

        // the crumb runs one at a time, so this start waits in the queue as long as the gate is closed
        var queued = await flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportAloneBehind, gate);
        await Task.Delay(ImpatientClusterFixture.ResponseTimeout * 2, TestContext.Current.CancellationToken);
        StartedCrumbs.Open(gate);

        (await StartedCrumbs.RunOf(running)).Input.ShouldBe(gate);
        (await StartedCrumbs.RunOf(queued)).Input.ShouldBe(gate);
    }
}
