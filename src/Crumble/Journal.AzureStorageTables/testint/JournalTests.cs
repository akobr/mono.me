using System.Text.Json;
using Azure;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>What the journal saves of a run of a crumb, read back with its reader.</summary>
public class JournalTests(JournalFixture fixture) : IClassFixture<JournalFixture>
{
    private readonly CrumbInnerExecutionContext _run = CreateRun(Guid.CreateVersion7());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private TablesJournalReader Reader => fixture.Reader;

    [Fact]
    public async Task The_beginning_of_a_run_is_saved_with_its_input()
    {
        _run.Input = new Parcel("A-1", 2.5);

        await fixture.Journal.EnrollBeginningOfCrumb(_run);

        var record = await FindAsync();
        record.ShouldBe(new CrumbRecordEntity(
            DateOnly.FromDateTime(_run.StartTime.UtcDateTime),
            _run.ExecutionContext.Id,
            "Tests.Crumb",
            "default",
            VolumeKey: null,
            EventType: null,
            EventId: null,
            CrumbState.Executing,
            _run.StartTime,
            TimeSpan.Zero,
            new CrumbPayload(CrumbPayloadState.Stored, typeof(Parcel).ToString(), 25),
            CrumbPayload.None));
        (await Reader.ReadInputAsync<Parcel>(record, Cancellation)).ShouldBe(new Parcel("A-1", 2.5));
    }

    [Fact]
    public async Task The_end_of_a_run_completes_its_record()
    {
        _run.Input = "input";
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var beginning = await FindAsync();
        _run.Output = new List<Parcel> { new("A-1", 1), new("A-2", double.NaN) };

        await fixture.Journal.EnrollEndOfCrumb(_run);

        var end = await FindAsync();
        end.ExecutionDuration.ShouldBeGreaterThan(TimeSpan.Zero);
        end.Output.State.ShouldBe(CrumbPayloadState.Stored);
        end.ShouldBe(beginning with { State = CrumbState.Completed, ExecutionDuration = end.ExecutionDuration, Output = end.Output });
        (await Reader.ReadInputAsync<string>(end, Cancellation)).ShouldBe("input");
        (await Reader.ReadOutputAsync<List<Parcel>>(end, Cancellation)).ShouldBe([new("A-1", 1), new("A-2", double.NaN)]);
    }

    [Fact]
    public async Task A_run_without_an_input_and_an_output_has_none()
    {
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        await fixture.Journal.EnrollEndOfCrumb(_run);

        var record = await FindAsync();
        record.Input.ShouldBe(CrumbPayload.None);
        record.Output.ShouldBe(CrumbPayload.None);
        (await Reader.ReadInputAsync<Parcel>(record, Cancellation)).ShouldBeNull();
        (await Reader.ReadOutputAsync<int>(record, Cancellation)).ShouldBe(0);
    }

    [Fact]
    public async Task A_run_that_has_not_completed_has_no_output()
    {
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var running = await FindAsync();

        // the output of a run that a middleware has refused
        _run.Output = "output";
        _run.Exception = new InvalidOperationException("crumb");
        await fixture.Journal.EnrollEndOfCrumb(_run);
        var failed = await FindAsync();

        failed.State.ShouldBe(CrumbState.Failed);
        failed.Output.ShouldBe(CrumbPayload.None);
        await Should.ThrowAsync<InvalidOperationException>(Reader.ReadOutputAsync<string>(running, Cancellation));
        await Should.ThrowAsync<InvalidOperationException>(Reader.ReadOutputAsync<string>(failed, Cancellation));
    }

    [Fact]
    public async Task The_end_of_a_run_without_a_record_creates_none()
    {
        // half of a record could not be read, and with it the whole day
        var failure = await Should.ThrowAsync<RequestFailedException>(fixture.Journal.EnrollEndOfCrumb(_run));

        failure.ErrorCode.ShouldBe("ResourceNotFound");
        (await Reader.FindRunAsync(_run.ExecutionContext.Id, Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task The_event_and_the_place_of_a_run_are_saved()
    {
        var context = new CrumbExecutionContext { ContextKey = "tenant-a" };
        context.SetEvent(EventKeys.Message, "orders", "42");
        context.Properties[VolumeKeys.PropertyName] = "archive";
        _run.ExecutionContext = context;

        await fixture.Journal.EnrollBeginningOfCrumb(_run);

        var record = await FindAsync();
        record.EventType.ShouldBe("message");
        record.EventId.ShouldBe("orders/42");
        record.ContextKey.ShouldBe("tenant-a");
        record.VolumeKey.ShouldBe("archive");
    }

    [Fact]
    public async Task An_input_of_several_blocks_is_stored()
    {
        var text = string.Concat(Enumerable.Range(0, 1_500_000).Select(static number => (char)('a' + (number % 26))));
        _run.Input = new[] { text, text, text, text, text, text };

        await fixture.Journal.EnrollBeginningOfCrumb(_run);

        var record = await FindAsync();
        record.Input.State.ShouldBe(CrumbPayloadState.Stored);
        (await Reader.ReadInputAsync<string[]>(record, Cancellation)).ShouldBe([text, text, text, text, text, text]);
        var blob = fixture.Blobs
            .GetBlobContainerClient("crumble-journal")
            .GetBlobClient($"{record.Date:yyyy-MM-dd}/{record.CrumbId}/input.json");
        var properties = (await blob.GetPropertiesAsync(cancellationToken: Cancellation)).Value;
        properties.ContentType.ShouldBe("application/json");
        properties.ContentLength.ShouldBe(record.Input.Size!.Value);
    }

    [Fact]
    public async Task A_run_is_found_by_its_id_however_long_it_had_to_wait()
    {
        var made = DateTimeOffset.UtcNow.AddDays(-3);
        var run = CreateRun(Guid.CreateVersion7(made));

        await fixture.Journal.EnrollBeginningOfCrumb(run);
        await fixture.Journal.EnrollEndOfCrumb(run);

        var record = (await Reader.FindRunAsync(run.ExecutionContext.Id, Cancellation)).ShouldNotBeNull();
        record.Date.ShouldBe(DateOnly.FromDateTime(made.UtcDateTime));
        record.ExecutionStartedUtc.ShouldBe(run.StartTime);
        record.State.ShouldBe(CrumbState.Completed);
    }

    [Fact]
    public async Task The_runs_of_a_day_are_in_the_order_of_their_ids()
    {
        var noon = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var late = CreateRun(Guid.CreateVersion7(noon.AddHours(1)), "It's.One");
        var early = CreateRun(Guid.CreateVersion7(noon), "It's.One");
        var other = CreateRun(Guid.CreateVersion7(noon.AddMinutes(1)));
        var tomorrow = CreateRun(Guid.CreateVersion7(noon.AddDays(1)), "It's.One");

        foreach (var run in new[] { late, early, other, tomorrow })
        {
            await fixture.Journal.EnrollBeginningOfCrumb(run);
        }

        var day = new DateOnly(2026, 1, 2);
        (await IdsAsync(Reader.GetRunsAsync(day, cancellationToken: Cancellation))).ShouldBe([IdOf(early), IdOf(other), IdOf(late)]);
        (await IdsAsync(Reader.GetRunsAsync(day, "It's.One", Cancellation))).ShouldBe([IdOf(early), IdOf(late)]);
        (await IdsAsync(Reader.GetRunsAsync(day.AddDays(-1), cancellationToken: Cancellation))).ShouldBeEmpty();

        static Guid IdOf(CrumbInnerExecutionContext run) => run.ExecutionContext.Id;
    }

    [Fact]
    public async Task An_id_without_a_record_finds_nothing()
    {
        (await Reader.FindRunAsync(Guid.CreateVersion7(), Cancellation)).ShouldBeNull();
        await Should.ThrowAsync<ArgumentException>(Reader.FindRunAsync(Guid.NewGuid(), Cancellation));
    }

    [Fact]
    public async Task An_input_that_was_deleted_is_not_an_empty_one()
    {
        _run.Input = "input";
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var record = await FindAsync();
        await fixture.Blobs
            .GetBlobContainerClient("crumble-journal")
            .DeleteBlobAsync($"{record.Date:yyyy-MM-dd}/{record.CrumbId}/input.json", cancellationToken: Cancellation);

        var failure = await Should.ThrowAsync<InvalidOperationException>(Reader.ReadInputAsync<string>(record, Cancellation));

        failure.Message.ShouldContain("deleted");
    }

    [Fact]
    public async Task A_type_that_cannot_hold_all_of_an_input_is_refused()
    {
        var counter = new Counter();
        counter.Increase();
        _run.Input = counter;
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var record = await FindAsync();

        var failure = await Should.ThrowAsync<InvalidOperationException>(Reader.ReadInputAsync<Counter>(record, Cancellation));

        failure.Message.ShouldContain(nameof(Counter));
        (await Reader.ReadInputAsync<JsonElement>(record, Cancellation)).GetProperty("count").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task A_type_that_does_not_fit_an_input_is_refused()
    {
        _run.Input = "input";
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var record = await FindAsync();

        var failure = await Should.ThrowAsync<InvalidOperationException>(Reader.ReadInputAsync<Parcel>(record, Cancellation));

        failure.InnerException.ShouldBeOfType<JsonException>();
        failure.Message.ShouldContain(record.CrumbId.ToString());
    }

    [Fact]
    public async Task A_type_that_throws_while_an_input_is_read_is_refused()
    {
        _run.Input = new Order("A-1", []);
        await fixture.Journal.EnrollBeginningOfCrumb(_run);
        var record = await FindAsync();

        var failure = await Should.ThrowAsync<InvalidOperationException>(Reader.ReadInputAsync<Customer>(record, Cancellation));

        failure.InnerException.ShouldBeOfType<ArgumentNullException>();
        failure.Message.ShouldContain(record.CrumbId.ToString());
    }

    private static CrumbInnerExecutionContext CreateRun(Guid id, string crumbKey = "Tests.Crumb") => new()
    {
        CrumbKey = crumbKey,
        ExecutionContext = new OrleansCrumbExecutionContext { Id = id },
        Settings = new CrumbExecutionSetting(),
    };

    private static async Task<Guid[]> IdsAsync(IAsyncEnumerable<CrumbRecordEntity> runs) =>
        await runs.Select(static run => run.CrumbId).ToArrayAsync(Cancellation);

    private async Task<CrumbRecordEntity> FindAsync() =>
        (await Reader.FindRunAsync(_run.ExecutionContext.Id, Cancellation)).ShouldNotBeNull();

    private sealed record Parcel(string Id, double Weight);

    private sealed class Customer
    {
        public Customer(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            Name = name;
        }

        public string Name { get; }
    }

    private sealed class Counter
    {
        public int Count { get; private set; }

        public void Increase() => Count++;
    }
}
