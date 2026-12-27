using System.Net;
using System.Text.Json;
using Azure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>The record of a run says what became of its input and output, and is there whatever became of them.</summary>
public class PayloadTests
{
    private const int LargeLength = 3 * 1024 * 1024;

    /// <summary>In real time, so that a test whose fake time is not enough fails and does not hang.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly FakeStorage _storage = new();
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger<TablesJournalClient> _logger = new();
    private readonly TableJournalSettings _settings = new() { IsFullStoreEnabled = true };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IEnumerable<LogLevel> Levels => _logger.Entries.Select(static entry => entry.Level);

    [Fact]
    public async Task An_input_is_stored_before_its_record()
    {
        await CreateJournal().EnrollBeginningOfCrumb(CreateRun(new[] { 1, 2 }));

        _storage.Requests.Select(static request => request.IsUpload).ShouldBe([true, false]);
        _storage.Uploads.Single().Body.ShouldBe("[1,2]");
        InputOf(_storage.Rows.Single()).ShouldBe((CrumbPayloadState.Stored, "System.Int32[]", 5));
    }

    [Theory]
    [InlineData(6, CrumbPayloadState.Stored)]
    [InlineData(5, CrumbPayloadState.TooLarge)]
    [InlineData(1, CrumbPayloadState.TooLarge)]
    public async Task An_input_can_have_exactly_the_size_of_the_limit(long limit, CrumbPayloadState state)
    {
        _settings.MaxPayloadSize = limit;

        await CreateJournal().EnrollBeginningOfCrumb(CreateRun("text")); // with its quotes 6 bytes

        InputOf(_storage.Rows.Single()).ShouldBe((state, "System.String", 6));
        _storage.Uploads.Count().ShouldBe(state == CrumbPayloadState.Stored ? 1 : 0);
        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_input_that_is_much_larger_than_the_limit_is_only_counted()
    {
        _settings.MaxPayloadSize = 1000;

        await CreateJournal().EnrollBeginningOfCrumb(CreateRun(new[] { new string('a', LargeLength), "b" }));

        InputOf(_storage.Rows.Single()).ShouldBe((CrumbPayloadState.TooLarge, "System.String[]", LargeLength + 8));

        using var buffer = new PayloadBuffer(1000);
        buffer.Write(new byte[600]);
        buffer.Write(new byte[LargeLength]);
        buffer.Size.ShouldBe(LargeLength + 600);
        buffer.Length.ShouldBe(600);
    }

    [Fact]
    public async Task An_input_that_cannot_become_JSON_does_not_cost_the_record()
    {
        object[] inputs = [new Unreadable(), new List<Exception> { new InvalidOperationException("derived") }];

        foreach (var input in inputs)
        {
            await CreateJournal().EnrollBeginningOfCrumb(CreateRun(input));

            InputOf(_storage.Rows.Last()).ShouldBe((CrumbPayloadState.NotSerializable, input.GetType().ToString(), null));
        }

        _storage.Uploads.ShouldBeEmpty();
        Levels.ShouldBe([LogLevel.Warning, LogLevel.Warning]);
    }

    [Fact]
    public async Task An_input_that_the_storage_refuses_does_not_cost_the_record()
    {
        _storage.OnRequest = static (request, _) => Task.FromResult(request.IsUpload
            ? FakeStorage.Failure(request, HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch")
            : null);

        await CreateJournal().EnrollBeginningOfCrumb(CreateRun("text"));

        InputOf(_storage.Rows.Single()).ShouldBe((CrumbPayloadState.Failed, "System.String", 6));
        Levels.ShouldBe([LogLevel.Error]);
        _logger.Entries.Single().Exception.ShouldBeOfType<RequestFailedException>().ErrorCode.ShouldBe("AuthorizationPermissionMismatch");
    }

    /// <summary>A large object can need seconds. This says nothing about the storage, and must not cost the record.</summary>
    [Fact]
    public async Task Making_the_JSON_takes_none_of_the_time_of_the_record()
    {
        var guard = new JournalGuard(_time) { Timeout = TimeSpan.FromSeconds(4) };
        var journal = CreateJournal();

        await guard.RecordAsync(() => journal.EnrollBeginningOfCrumb(CreateRun(new Slow(_time))), static _ => { });

        InputOf(_storage.Rows.Single()).State.ShouldBe(CrumbPayloadState.Stored);
        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_input_that_takes_too_long_is_given_up_and_does_not_cost_the_record()
    {
        var upload = Hang(static request => request.IsUpload);

        var beginning = CreateJournal().EnrollBeginningOfCrumb(CreateRun("text"));
        await upload.Asked.WaitAsync(Patience, Cancellation);
        _time.Advance(TimeSpan.FromSeconds(1.9));
        await Task.Delay(50, Cancellation);
        beginning.IsCompleted.ShouldBeFalse();

        // half of the time of a record, so that the other half is left for the row
        _time.Advance(TimeSpan.FromSeconds(0.1));
        await beginning.WaitAsync(Patience, Cancellation);

        InputOf(_storage.Rows.Single()).ShouldBe((CrumbPayloadState.Failed, "System.String", 6));
        await upload.Cancelled.WaitAsync(Patience, Cancellation);
        Levels.ShouldBe([LogLevel.Error]);
    }

    [Fact]
    public async Task A_large_input_that_takes_too_long_does_not_stop_the_small_ones()
    {
        var journal = CreateJournal();
        var upload = Hang(static request => request.IsUpload && request.Body.Length > 1024 * 1024);
        var beginning = journal.EnrollBeginningOfCrumb(CreateRun(new string('a', LargeLength)));
        await upload.Asked.WaitAsync(Patience, Cancellation);
        _time.Advance(TimeSpan.FromSeconds(2));
        await beginning.WaitAsync(Patience, Cancellation);

        await journal.EnrollBeginningOfCrumb(CreateRun("small"));
        await journal.EnrollBeginningOfCrumb(CreateRun(new string('b', LargeLength)));

        // the second large one is not even tried
        _storage.Uploads.Count().ShouldBe(2);
        _storage.Rows.Select(static row => InputOf(row).State).ShouldBe([CrumbPayloadState.Failed, CrumbPayloadState.Stored, CrumbPayloadState.Failed]);

        _time.Advance(TimeSpan.FromSeconds(7));
        _storage.OnRequest = static (_, _) => Task.FromResult<HttpResponseMessage?>(null);
        await journal.EnrollBeginningOfCrumb(CreateRun(new string('b', LargeLength)));
        InputOf(_storage.Rows.Last()).State.ShouldBe(CrumbPayloadState.Stored);
    }

    [Fact]
    public async Task A_guard_without_a_limit_waits_for_an_input_as_long_as_it_takes()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _storage.OnRequest = (request, _) =>
        {
            asked.TrySetResult();
            return request.IsUpload ? answer.Task : Task.FromResult<HttpResponseMessage?>(null);
        };

        var beginning = CreateJournal(Timeout.InfiniteTimeSpan).EnrollBeginningOfCrumb(CreateRun("text"));
        await asked.Task.WaitAsync(Patience, Cancellation);
        _time.Advance(TimeSpan.FromDays(1));
        await Task.Delay(50, Cancellation);
        beginning.IsCompleted.ShouldBeFalse();
        answer.SetResult(null);
        await beginning.WaitAsync(Patience, Cancellation);

        InputOf(_storage.Rows.Single()).State.ShouldBe(CrumbPayloadState.Stored);
    }

    [Fact]
    public async Task An_input_whose_answer_was_lost_is_stored()
    {
        LoseFirstAnswer(static request => request.IsUpload);

        await CreateJournal().EnrollBeginningOfCrumb(CreateRun("text"));

        InputOf(_storage.Rows.Single()).State.ShouldBe(CrumbPayloadState.Stored);

        // the storage would refuse the second try of an upload that is only for a new blob
        _storage.Uploads.Select(static upload => upload.IsOnlyForNew).ShouldBe([false, false]);
        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_record_whose_answer_was_lost_is_saved()
    {
        LoseFirstAnswer(static request => request.IsRow, static request => FakeStorage.Failure(request, HttpStatusCode.Conflict, "EntityAlreadyExists"));

        await CreateJournal().EnrollBeginningOfCrumb(CreateRun("text"));

        _storage.Rows.Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_record_that_the_storage_refuses_fails()
    {
        _storage.OnRequest = static (request, _) => Task.FromResult(request.IsRow
            ? FakeStorage.Failure(request, HttpStatusCode.NotFound, "TableNotFound")
            : null);
        var journal = CreateJournal();
        var run = CreateRun("text");

        (await Should.ThrowAsync<RequestFailedException>(journal.EnrollBeginningOfCrumb(run))).ErrorCode.ShouldBe("TableNotFound");
        (await Should.ThrowAsync<RequestFailedException>(journal.EnrollEndOfCrumb(run))).ErrorCode.ShouldBe("TableNotFound");
    }

    [Fact]
    public async Task The_time_of_the_output_is_not_in_the_duration()
    {
        var journal = CreateJournal();
        _storage.OnRequest = static async (request, cancellationToken) =>
        {
            await Task.Delay(request.IsUpload ? 500 : 0, cancellationToken);
            return null;
        };
        var run = CreateRun(null);
        run.Output = "text";

        await journal.EnrollEndOfCrumb(run);

        TimeSpan.Parse(_storage.Rows.Single().GetProperty("ExecutionDuration").GetString()!, null).ShouldBeLessThan(TimeSpan.FromMilliseconds(500));
    }

    private static CrumbInnerExecutionContext CreateRun(object? input) => new()
    {
        CrumbKey = "Tests.Crumb",
        ExecutionContext = new CrumbExecutionContext(),
        Settings = new CrumbExecutionSetting(),
        Input = input,
    };

    private static (CrumbPayloadState State, string? Type, long? Size) InputOf(JsonElement row) => (
        (CrumbPayloadState)row.GetProperty("InputState").GetInt32(),
        row.TryGetProperty("InputType", out var type) ? type.GetString() : null,
        row.TryGetProperty("InputSize", out var size) && size.GetString() is { } text ? long.Parse(text, null) : null);

    private TablesJournalClient CreateJournal(TimeSpan? timeout = null) => new(
        _storage.Tables,
        Options.Create(_settings),
        new JournalGuard(_time) { Timeout = timeout ?? TimeSpan.FromSeconds(4), Pause = TimeSpan.FromSeconds(7) },
        _logger,
        new ServiceCollection().AddSingleton(_storage.Blobs).BuildServiceProvider(),
        _time);

    private (Task Asked, Task Cancelled) Hang(Func<StorageRequest, bool> isHanging)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _storage.OnRequest = async (request, cancellationToken) =>
        {
            if (isHanging(request))
            {
                await using var registration = cancellationToken.Register(cancelled.SetResult);
                asked.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return null;
        };
        return (asked.Task, cancelled.Task);
    }

    private void LoseFirstAnswer(Func<StorageRequest, bool> isLost, Func<StorageRequest, HttpResponseMessage>? secondAnswer = null)
    {
        var tries = 0;
        _storage.OnRequest = (request, _) =>
        {
            if (!isLost(request))
            {
                return Task.FromResult<HttpResponseMessage?>(null);
            }

            return tries++ == 0 ? throw new HttpRequestException("The connection was closed.") : Task.FromResult(secondAnswer?.Invoke(request));
        };
    }

    private sealed class Slow(FakeTimeProvider time)
    {
        public string Text
        {
            get
            {
                time.Advance(TimeSpan.FromMinutes(1));
                return "text";
            }
        }
    }

    private sealed class Unreadable
    {
        public string Text => throw new InvalidOperationException("no text");
    }
}
