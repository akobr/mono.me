using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>What the journal creates in a new storage account when its host starts.</summary>
public class StartupTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_creates_what_is_missing()
    {
        var container = azurite.Blobs.GetBlobContainerClient("crumble-journal");

        // without inputs and outputs, an application needs no blobs
        using (var host = await azurite.StartHostAsync(static settings => settings.IsFullStoreEnabled = false, hasBlobs: false))
        {
            await host.StopAsync(Cancellation);
        }

        (await TablesAsync()).ShouldContain("Crumbs");
        (await container.ExistsAsync(Cancellation)).Value.ShouldBeFalse();

        // the table is there already, and in the second round the container too
        for (var round = 0; round < 2; round++)
        {
            using var host = await azurite.StartHostAsync();
            await host.StopAsync(Cancellation);
        }

        (await TablesAsync()).ShouldContain("Crumbs");
        (await container.GetPropertiesAsync(cancellationToken: Cancellation)).Value.PublicAccess.ShouldBe(PublicAccessType.None);
    }

    [Fact]
    public async Task A_journal_that_stores_no_inputs_and_outputs_records_the_rest()
    {
        using var host = await azurite.StartHostAsync(static settings => settings.IsFullStoreEnabled = false, hasBlobs: false);
        var journal = host.Services.GetRequiredService<IJournalClient>();
        var reader = host.Services.GetRequiredService<TablesJournalReader>();
        var run = new CrumbInnerExecutionContext
        {
            CrumbKey = "Tests.Crumb",
            ExecutionContext = new CrumbExecutionContext(),
            Settings = new CrumbExecutionSetting(),
            Input = "input",
            Output = "output",
        };

        await journal.EnrollBeginningOfCrumb(run);
        await journal.EnrollEndOfCrumb(run);

        var record = (await reader.FindRunAsync(run.ExecutionContext.Id, Cancellation)).ShouldNotBeNull();
        record.State.ShouldBe(CrumbState.Completed);
        record.Input.ShouldBe(new CrumbPayload(CrumbPayloadState.NotEnabled, "System.String"));
        record.Output.ShouldBe(new CrumbPayload(CrumbPayloadState.NotEnabled, "System.String"));
        (await Should.ThrowAsync<InvalidOperationException>(reader.ReadInputAsync<string>(record, Cancellation)))
            .Message.ShouldContain(nameof(CrumbPayloadState.NotEnabled));
        await host.StopAsync(Cancellation);
    }

    private async Task<string[]> TablesAsync() =>
        await azurite.Tables.QueryAsync(cancellationToken: Cancellation).Select(static table => table.Name).ToArrayAsync(Cancellation);
}
