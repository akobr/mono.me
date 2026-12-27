using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Azure;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Deleting;

// The state of one claimed job while it runs: the job as last saved with its ETag, and the stage, cursor and report the
// run has reached since.
public sealed partial class DeletionWorker
{
    private sealed class PurgeContext
    {
        private double _unpaced;

        public PurgeContext(DeletionEntity job, string eTag, PurgeRun run, DateTimeOffset savedAt)
        {
            Job = job;
            ETag = eTag;
            Run = run;
            SavedAt = savedAt;
            Stage = job.Stage;
            Cursor = PurgeCursor.Parse(job.Cursor);
            Report = job.Report ?? new DeletionReport();
        }

        // The job as last saved.
        public DeletionEntity Job { get; private set; }

        public string ETag { get; private set; }

        public PurgeRun Run { get; }

        public DateTimeOffset SavedAt { get; private set; }

        public DeletionStage Stage { get; set; }

        public PurgeCursor Cursor { get; set; }

        public DeletionReport Report { get; set; }

        // Something was removed (or a stage passed) in this run: the failures in a row start again.
        public bool MadeProgress { get; private set; }

        public string Organization => Job.Organization;

        // The project of a project's or a view's job.
        public string Project => Job.Project ?? ProjectOf(Job.Key);

        public void Progressed()
        {
            MadeProgress = true;
        }

        public void AddItems(string kind, int count)
        {
            if (count <= 0)
            {
                return;
            }

            var items = new Dictionary<string, int>(Report.Items, StringComparer.Ordinal);
            items[kind] = items.GetValueOrDefault(kind) + count;
            Report = Report with { Items = items };
            Progressed();
        }

        // Records the charge of an operation in the report; the pacer waits for it at the next PaceAsync.
        public void Charge(double requestCharge)
        {
            if (double.IsFinite(requestCharge) && requestCharge > 0)
            {
                Report = Report with { RequestCharge = Report.RequestCharge + requestCharge };
                _unpaced += requestCharge;
            }
        }

        // The estimated charge of an operation that reports none (a machine delete): paced, not reported.
        public void Estimate(double requestCharge)
        {
            _unpaced += requestCharge;
        }

        // Waits as long as the charges since the last wait take at the budget. It runs after the work's counts are
        // recorded, so a cancellation during the wait loses none of them.
        public async Task PaceAsync(CancellationToken cancellationToken)
        {
            var charge = _unpaced;
            _unpaced = 0;
            await Run.Pacer.SpendAsync(charge, cancellationToken);
        }

        public void Saved(DeletionEntity job, string eTag, DateTimeOffset savedAt)
        {
            Job = job;
            ETag = eTag;
            SavedAt = savedAt;
        }

        // The job at this point of the run: still Purging, with the lease given and, when the run stops on its own, the
        // time the next run may take it (the lease's end). Progress clears the failures in a row.
        public DeletionEntity Checkpoint(DateTimeOffset leaseUntil, DateTimeOffset? nextAttemptAt = null)
        {
            return Job with
            {
                Status = DeletionStatus.Purging,
                Stage = Stage,
                Cursor = Cursor.ToJson(),
                Report = Report,
                LeaseUntil = leaseUntil,
                NextAttemptAt = nextAttemptAt ?? Job.NextAttemptAt,
                Attempts = MadeProgress ? 0 : Job.Attempts,
                LastError = MadeProgress ? null : Job.LastError,
            };
        }

        // The job after a failed attempt: Failed at its checkpoint, tried again after the backoff of its failures in a row.
        public DeletionEntity Failure(Exception exception, DateTimeOffset now)
        {
            var attempts = (MadeProgress ? 0 : Job.Attempts) + 1;

            return Job with
            {
                Status = DeletionStatus.Failed,
                Stage = Stage,
                Cursor = Cursor.ToJson(),
                Report = Report,
                LeaseUntil = null,
                Attempts = attempts,
                LastError = DeletionErrors.Describe(Stage, exception, StatusOf(exception)),
                NextAttemptAt = DeletionBackoff.NextAttemptAt(now, attempts),
            };
        }

        // The HTTP status of a service's refusal, all that the job keeps of it.
        private static int? StatusOf(Exception exception) => exception switch
        {
            CosmosException cosmos => (int)cosmos.StatusCode,
            RequestFailedException { Status: > 0 } azure => azure.Status,
            HttpRequestException { StatusCode: { } status } => (int)status,
            PurgeThrottledException => (int)HttpStatusCode.TooManyRequests,
            _ => null,
        };

        // The job as its last batch stores it: Purged, a receipt with its ttl.
        public DeletionEntity Purged(DateTimeOffset now, DeletionReport report)
        {
            return Job with
            {
                Status = DeletionStatus.Purged,
                Stage = DeletionStage.Done,
                Cursor = null,
                Report = report,
                CompletedAt = now,
                LeaseUntil = null,
                Attempts = 0,
                LastError = null,
                TimeToLiveInSeconds = DeletionTiming.ReceiptTimeToLiveSeconds,
            };
        }
    }

    // Where a stage is: the index of the next project of an organization, the machine whose delete started, and the
    // continuation of the scan of the accounts. Stored as JSON in the job's Cursor.
    private sealed record PurgeCursor
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        };

        public static PurgeCursor Start { get; } = new();

        public int Project { get; init; }

        // The machine the run was about to delete when it saved: deleted by then or not, it is counted once on resume.
        public string? Machine { get; init; }

        public string? Continuation { get; init; }

        // A cursor that cannot be read starts its stage again; every stage may repeat.
        public static PurgeCursor Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Start;
            }

            try
            {
                return JsonSerializer.Deserialize<PurgeCursor>(json, Options) ?? Start;
            }
            catch (JsonException)
            {
                return Start;
            }
        }

        public string? ToJson()
        {
            return this == Start ? null : JsonSerializer.Serialize(this, Options);
        }
    }
}
