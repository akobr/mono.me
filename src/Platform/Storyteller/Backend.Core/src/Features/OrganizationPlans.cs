using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Features;

// The plans of the organizations, from the documents of the operator's project. An instance keeps what it read for a
// minute; the answer is evaluated at every call, so an end is exact to the moment.
public sealed class OrganizationPlans : IOrganizationPlans
{
    public static readonly TimeSpan CacheExpiration = TimeSpan.FromSeconds(60);

    // After a read that failed, so a short outage of the store is over soon.
    public static readonly TimeSpan FailureCacheExpiration = TimeSpan.FromSeconds(10);

    private const int MaxSaveAttempts = 3;

    private readonly IOrganizationPlanSource _source;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrganizationPlans> _logger;
    private readonly bool _isEnabled;
    private readonly DateTimeOffset _introducedAt;
    private readonly string _ownOrganization;
    private readonly PlanEvaluation _evaluation;

    // One entry per organization that asked, and there are only as many as exist: every caller has checked the access of
    // the request to the organization before.
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _reported = new(StringComparer.Ordinal);
    private volatile Definitions? _definitions;

    public OrganizationPlans(
        IOrganizationPlanSource source,
        IOptions<PlanOptions> options,
        TimeProvider timeProvider,
        ILogger<OrganizationPlans> logger)
    {
        _source = source;
        _timeProvider = timeProvider;
        _logger = logger;
        var settings = options.Value;
        _isEnabled = settings.Enabled;
        settings.TryGetIntroducedAt(out _introducedAt);
        settings.TryGetProject(out _ownOrganization, out _);
        _evaluation = new PlanEvaluation(_introducedAt, settings.GraceDays);
    }

    public async ValueTask<OrganizationPlan> GetAsync(string organization, CancellationToken cancellationToken = default)
    {
        return (await GetKnownAsync(organization, type: null, cancellationToken)).Plan;
    }

    public async ValueTask<OrganizationPlan> GetAsync(string organization, string type, CancellationToken cancellationToken = default)
    {
        return (await GetKnownAsync(organization, type, cancellationToken)).Plan;
    }

    public async ValueTask<OrganizationPlan> GetForNewAsync(string organization, string feature, CancellationToken cancellationToken = default)
    {
        var (plan, isRecorded) = await GetKnownAsync(organization, type: null, cancellationToken);

        if (plan.State == PlanState.None || !PlatformFeatures.IsDecidedByPlan(feature))
        {
            return plan;
        }

        var isForMachines = PlatformFeatures.IsOfMachines(feature);

        if (plan.Includes(feature) && (!isForMachines || isRecorded))
        {
            return plan;
        }

        for (var attempt = 1; ; attempt++)
        {
            (plan, isRecorded) = await ReadAsync(organization, isFresh: true, cancellationToken);

            if (isRecorded || !isForMachines || !plan.Includes(feature))
            {
                return plan;
            }

            if (attempt >= MaxSaveAttempts)
            {
                throw new ConflictException($"The plan of the organization '{organization}' could not be recorded, try again.", ErrorCodes.Conflict);
            }
        }
    }

    // IsRecorded belongs to the entry that gave this plan: another request may replace that entry at any time.
    private async ValueTask<(OrganizationPlan Plan, bool IsRecorded)> GetKnownAsync(string organization, string? type, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        var now = _timeProvider.GetUtcNow();

        if (!IsDecidedByPlan(organization, now))
        {
            return (OrganizationPlan.Unlimited(organization), true);
        }

        return _entries.TryGetValue(organization, out var entry) && now < entry.ValidUntil && !HasNewEnd(entry, now) && (type is null || type == entry.Facts.Type)
            ? (Evaluate(organization, entry, now), entry.IsRecorded)
            : await ReadAsync(organization, isFresh: false, cancellationToken);
    }

    // The operator's organization is decided before anything is read: its machines are the ones that repair the documents,
    // and the API reads its own configuration as one of them.
    private bool IsDecidedByPlan(string organization, DateTimeOffset now)
    {
        return _isEnabled && now >= _introducedAt && !string.Equals(organization, _ownOrganization, StringComparison.OrdinalIgnoreCase);
    }

    private OrganizationPlan Evaluate(string organization, Entry entry, DateTimeOffset now)
    {
        return _evaluation.Evaluate(organization, entry.Facts, entry.Catalog, entry.Subscription, now);
    }

    // What follows an end that was reached since the read isn't recorded yet.
    private static bool HasNewEnd(Entry entry, DateTimeOffset now) => entry.NextEnd is { } end && end <= now;

    // IsRecorded: also when the documents can't be read. There is nothing to record then: what is recorded, or that nothing
    // is, decides.
    private async Task<(OrganizationPlan Plan, bool IsRecorded)> ReadAsync(string organization, bool isFresh, CancellationToken cancellationToken)
    {
        var definitionsTask = ReadDefinitionsAsync(isFresh, cancellationToken);
        var subscriptionTask = ReadSubscriptionAsync(organization, cancellationToken);
        var factsTask = ReadFactsAsync(organization, cancellationToken);
        await Task.WhenAll(definitionsTask, subscriptionTask, factsTask);

        var now = _timeProvider.GetUtcNow();
        var definitions = await definitionsTask;
        var subscription = await subscriptionTask;
        var facts = await factsTask;

        // The organization itself can't be read: what was known of it goes on. Without that nothing about it is known, not
        // even its type.
        var known = facts ?? (_entries.TryGetValue(organization, out var earlier) && earlier.HasFacts ? earlier.Facts : null);
        var entry = new Entry(known ?? new OrganizationPlanFacts(OrganizationTypes.Commercial), definitions.Catalog, known is null ? null : subscription)
        {
            HasFacts = known is not null,
        };

        // A plan without a definition stops the evaluation only until it is over.
        DateTimeOffset? undefinedPlanEnd = null;

        if (PlanEvaluation.FindUndefinedPlan(entry.Facts, definitions.Catalog, subscription, now) is { } name)
        {
            undefinedPlanEnd = subscription!.ExpiresAt;
            Report($"plan:{organization}", $"the plan '{name}' of the organization '{organization}' has no definition");
        }
        else if (subscription is not null && definitions.Catalog is not null)
        {
            _reported.TryRemove($"plan:{organization}", out _);
        }

        var plan = Evaluate(organization, entry, now);
        var record = _evaluation.ToRecord(plan, now);

        if (record is null || record.SaysTheSameAs(entry.Facts.Record))
        {
            entry = entry with { IsRecorded = true };
        }
        else if (facts is not null && await TrySaveAsync(organization, entry.Facts, record, cancellationToken))
        {
            // Without the version it was read with: the next write reads the organization again.
            entry = entry with { Facts = entry.Facts with { Record = record, ETag = null }, IsRecorded = true };
        }

        var isWhole = facts is not null && plan.State == PlanState.Current && entry.IsRecorded;
        var validUntil = now + (isWhole ? CacheExpiration : FailureCacheExpiration);
        _entries[organization] = entry with
        {
            // The definitions may have been read before, for another organization. A failure is kept for its own time
            // from the end of these reads, which may have taken longer than the definitions are valid.
            ValidUntil = isWhole && definitions.ValidUntil < validUntil ? definitions.ValidUntil : validUntil,
            NextEnd = plan.Features.Where(feature => feature.IsIncluded).Select(feature => feature.ExpiresAt).Append(plan.ExpiresAt).Append(undefinedPlanEnd).Min(),
        };
        return (plan, entry.IsRecorded);
    }

    private async Task<Definitions> ReadDefinitionsAsync(bool isFresh, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();

        if (!isFresh && _definitions is { } known && now < known.ValidUntil)
        {
            return known;
        }

        var catalog = await TryReadAsync(
            "definitions",
            $"the definitions ({PlanCatalog.MemberName} of the configuration of rst.storyteller)",
            async () =>
            {
                var document = await _source.ReadDefinitionsAsync(cancellationToken)
                    ?? throw new FormatException("The configuration doesn't exist.");
                var parsed = PlanCatalog.Parse(document.Content, document.ModifiedAt);
                ReportIgnored("definitions", parsed.Problems);
                return parsed;
            },
            cancellationToken);

        // A read that fails may take longer than its failure is kept, so that counts from the end of the read.
        return _definitions = new Definitions(catalog, catalog is null ? _timeProvider.GetUtcNow() + FailureCacheExpiration : now + CacheExpiration);
    }

    private Task<PlanSubscription?> ReadSubscriptionAsync(string organization, CancellationToken cancellationToken)
    {
        return TryReadAsync(
            $"subscription:{organization}",
            $"the plan of the organization '{organization}' ({PlanSubscription.MemberName} of the configuration of usg.{organization}.storyteller)",
            async () =>
            {
                var document = await _source.ReadSubscriptionAsync(organization, cancellationToken);
                var parsed = document is null ? PlanSubscription.None : PlanSubscription.Parse(document.Content, document.ModifiedAt);
                ReportIgnored($"subscription:{organization}", parsed.Problems);
                return parsed;
            },
            cancellationToken);
    }

    private Task<OrganizationPlanFacts?> ReadFactsAsync(string organization, CancellationToken cancellationToken)
    {
        return TryReadAsync(
            $"organization:{organization}",
            $"the organization '{organization}'",
            async () => await _source.ReadOrganizationAsync(organization, cancellationToken)
                ?? throw new FormatException("The organization doesn't exist."),
            cancellationToken);
    }

    // A failure of the store or a mistake in a document must not stop the machines of an organization, so it is a state of
    // the answer, and an error in the log: once, for as long as it stays the same.
    private async Task<T?> TryReadAsync<T>(string subject, string description, Func<Task<T>> read, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            var value = await read();

            if (_reported.TryRemove(subject, out _))
            {
                _logger.LogInformation("Plans: {Subject} can be read again.", description);
            }

            return value;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The message of a failed request names the request, so it would be news every time.
            Report(subject, exception is FormatException ? $"{description} can't be used: {exception.Message}" : $"{description} can't be read", exception);
            return null;
        }
    }

    private async Task<bool> TrySaveAsync(string organization, OrganizationPlanFacts facts, OrganizationPlanRecord record, CancellationToken cancellationToken)
    {
        try
        {
            return await _source.TrySaveRecordAsync(organization, facts, record, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Plans: the last known plan of the organization '{Organization}' could not be recorded; the next read tries it again.", organization);
            return false;
        }
    }

    private void ReportIgnored(string subject, IReadOnlyList<string> problems)
    {
        var text = string.Join(" ", problems);
        var key = $"ignored:{subject}";

        if (text.Length < 1)
        {
            _reported.TryRemove(key, out _);
        }
        else if (IsNews(key, text))
        {
            _logger.LogWarning("Plans: {Problems}", text);
        }
    }

    private void Report(string subject, string problem, Exception? exception = null)
    {
        if (IsNews(subject, problem))
        {
            _logger.LogError(exception, "Plans: {Problem}. The last known plan decides, and an organization without one keeps what it has.", problem.TrimEnd('.'));
        }
    }

    private bool IsNews(string subject, string text)
    {
        var isNews = !_reported.TryGetValue(subject, out var reported) || !string.Equals(reported, text, StringComparison.Ordinal);
        _reported[subject] = text;
        return isNews;
    }

    private sealed record Definitions(PlanCatalog? Catalog, DateTimeOffset ValidUntil);

    private sealed record Entry(OrganizationPlanFacts Facts, PlanCatalog? Catalog, PlanSubscription? Subscription)
    {
        public DateTimeOffset ValidUntil { get; init; }

        // Facts were read, now or before.
        public bool HasFacts { get; init; }

        // When the plan or the first included feature ends. The free plan that follows may include what the plan doesn't,
        // also when the plan has no definition.
        public DateTimeOffset? NextEnd { get; init; }

        // The access point says what the evaluation says, or there is nothing to say.
        public bool IsRecorded { get; init; }
    }
}
