using Azure.Data.Tables;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>What the journal saves of a run of a crumb, read back from the table.</summary>
public class TablesJournalClientTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private readonly CrumbInnerExecutionContext _context = new()
    {
        CrumbKey = "Tests.Crumb",
        ExecutionContext = new CrumbExecutionContext(),
        Settings = new CrumbExecutionSetting(),
    };

    private TablesJournalClient Journal => new(azurite.Service);

    [Fact]
    public async Task The_beginning_of_a_crumb_is_saved_as_executing()
    {
        await Journal.EnrollBeginningOfCrumb(_context);

        var record = await ReadAsync();
        record.CrumbId.ShouldBe(_context.ExecutionContext.Id);
        record.CrumbKey.ShouldBe("Tests.Crumb");
        record.State.ShouldBe(CrumbState.Executing);
        record.Date.ShouldBe(DateOnly.FromDateTime(_context.StartTime.UtcDateTime));
        record.ExecutionStartedUtc.ShouldBe(TimeOnly.FromDateTime(_context.StartTime.UtcDateTime));
        record.ExecutionDuration.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task The_end_of_a_crumb_completes_the_same_record()
    {
        await Journal.EnrollBeginningOfCrumb(_context);
        var beginning = await ReadAsync();

        await Journal.EnrollEndOfCrumb(_context);

        var end = await ReadAsync();
        end.ExecutionDuration.ShouldBeGreaterThan(TimeSpan.Zero);
        end.ShouldBe(beginning with { State = CrumbState.Completed, ExecutionDuration = end.ExecutionDuration });
    }

    [Fact]
    public async Task The_end_of_a_crumb_with_a_failure_is_saved_as_failed()
    {
        await Journal.EnrollBeginningOfCrumb(_context);
        _context.Exception = new InvalidOperationException("crumb");

        await Journal.EnrollEndOfCrumb(_context);

        (await ReadAsync()).State.ShouldBe(CrumbState.Failed);
    }

    [Fact]
    public async Task The_trigger_of_a_crumb_is_saved()
    {
        var actionId = Guid.NewGuid();
        _context.ExecutionContext.Properties["#Crumble.Exec.ActionType"] = "time";
        _context.ExecutionContext.Properties["#Crumble.Exec.ActionId"] = actionId.ToString("D");

        await Journal.EnrollBeginningOfCrumb(_context);

        var record = await ReadAsync();
        record.ActionType.ShouldBe("time");
        record.ActionId.ShouldBe(actionId);
    }

    private async Task<CrumbRecordEntity> ReadAsync()
    {
        var id = _context.ExecutionContext.Id.ToString("D");
        var rows = await azurite.Crumbs
            .QueryAsync<TableEntity>(row => row.RowKey == id, cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        return CrumbRecordEntity.FromTableEntity(rows.ShouldHaveSingleItem());
    }
}
