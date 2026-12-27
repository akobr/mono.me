namespace _42.Platform.Storyteller.Features;

// Decides what an organization has at one moment, from what was read. Pure, so the same reads give the same answer on
// every instance.
public sealed class PlanEvaluation
{
    private readonly DateTimeOffset _introducedAt;
    private readonly TimeSpan _grace;

    public PlanEvaluation(DateTimeOffset introducedAt, int graceDays)
    {
        _introducedAt = introducedAt;
        _grace = TimeSpan.FromDays(graceDays);
    }

    // catalog, subscription: null when it can't be read or has a mistake. subscription is PlanSubscription.None for an
    // organization without the document.
    public OrganizationPlan Evaluate(string organization, OrganizationPlanFacts facts, PlanCatalog? catalog, PlanSubscription? subscription, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(facts);

        subscription = OfThisOrganization(facts, subscription);

        return catalog is not null && subscription is not null && !IsWithoutDefinition(catalog, subscription, now)
            ? EvaluateCurrent(organization, facts, catalog, subscription, now)
            : facts.Record is { } record
                ? EvaluateLastKnown(organization, facts, record, catalog, now)
                : EvaluateUnknown(organization, facts, catalog ?? PlanCatalog.BuiltIn, now);
    }

    // The assigned plan that has no definition, else null. That is a mistake in one of the two documents, not a plan
    // without features, so the last known plan decides; a plan that is over needs no definition any more.
    public static string? FindUndefinedPlan(OrganizationPlanFacts facts, PlanCatalog? catalog, PlanSubscription? subscription, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return catalog is not null && OfThisOrganization(facts, subscription) is { } own && IsWithoutDefinition(catalog, own, now)
            ? own.Plan
            : null;
    }

    // What to keep on the access point; null unless the documents were read, because the last known plan is no news.
    public OrganizationPlanRecord? ToRecord(OrganizationPlan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.State != PlanState.Current)
        {
            return null;
        }

        var included = plan.Features.Where(feature => feature.IsIncluded).ToList();

        return new OrganizationPlanRecord
        {
            Plan = plan.Name,
            Features = included.Select(feature => feature.Name).ToList(),
            ExpiresAt = included
                .Where(feature => feature.ExpiresAt is not null)
                .ToDictionary(feature => feature.Name, feature => feature.ExpiresAt!.Value, StringComparer.Ordinal),
            EndedAt = plan.Features
                .Where(feature => !feature.IsIncluded && feature.WorksUntil is not null)
                .ToDictionary(feature => feature.Name, feature => feature.WorksUntil!.Value - _grace, StringComparer.Ordinal),
            SeenAt = now,
        };
    }

    private OrganizationPlan EvaluateCurrent(string organization, OrganizationPlanFacts facts, PlanCatalog catalog, PlanSubscription subscription, DateTimeOffset now)
    {
        // A plan of the other type is over: the organization was switched after it was assigned.
        var definition = catalog.Find(subscription.Plan);
        var assigned = definition?.OrganizationType == facts.Type ? definition : null;
        var isAssigned = assigned is not null && !HasPassed(subscription.ExpiresAt, now);
        var plan = isAssigned ? assigned! : catalog.FreeOf(facts.Type);
        var planExpiresAt = isAssigned ? subscription.ExpiresAt : null;
        var changedAt = GetChangeTime(facts, catalog, subscription, now);

        var features = PlatformFeatures.DecidedByPlan.Select(name =>
        {
            var isAddOn = !plan.Included.Contains(name, StringComparer.Ordinal);
            var hasAddOn = subscription.AddOns.TryGetValue(name, out var addOnExpiresAt);
            var isAdded = hasAddOn && !HasPassed(addOnExpiresAt, now);

            if (!isAddOn || isAdded)
            {
                // Both: the feature ends with the later of the two.
                var expiresAt = isAddOn ? addOnExpiresAt
                    : isAdded ? LaterEnd(planExpiresAt, addOnExpiresAt)
                    : planExpiresAt;
                return new PlanFeature(name, IsIncluded: true, isAddOn, expiresAt);
            }

            // What a plan without a definition included isn't known, so it may have been this feature.
            var wasInPlan = definition is null ? subscription.Plan is not null : assigned?.Included.Contains(name, StringComparer.Ordinal) == true;
            var endedAt = GetEnd(facts, name, changedAt, subscription.ModifiedAt, now, wasInPlan ? subscription.ExpiresAt : null, hasAddOn ? addOnExpiresAt : null);
            return new PlanFeature(name, IsIncluded: false, plan.AddOns.Contains(name, StringComparer.Ordinal), WorksUntil: endedAt + _grace);
        });

        return new OrganizationPlan(organization, PlanState.Current, now, features)
        {
            Name = plan.Name,
            Title = plan.Title,
            ExpiresAt = planExpiresAt,
        };
    }

    private OrganizationPlan EvaluateLastKnown(string organization, OrganizationPlanFacts facts, OrganizationPlanRecord record, PlanCatalog? catalog, DateTimeOffset now)
    {
        var features = PlatformFeatures.DecidedByPlan.Select(name =>
        {
            var expiresAt = GetTime(record.ExpiresAt, name);

            return record.Features?.Contains(name, StringComparer.Ordinal) == true && !HasPassed(expiresAt, now)
                ? new PlanFeature(name, IsIncluded: true, ExpiresAt: expiresAt)
                : new PlanFeature(name, IsIncluded: false, WorksUntil: GetEnd(facts, name, now, null, now) + _grace);
        });

        return new OrganizationPlan(organization, PlanState.LastKnown, now, features)
        {
            Name = record.Plan,
            Title = catalog?.Find(record.Plan)?.Title ?? record.Plan,
        };
    }

    private static OrganizationPlan EvaluateUnknown(string organization, OrganizationPlanFacts facts, PlanCatalog catalog, DateTimeOffset now)
    {
        var free = catalog.FreeOf(facts.Type);

        return new OrganizationPlan(
            organization,
            PlanState.Unknown,
            now,
            PlatformFeatures.DecidedByPlan.Select(name => new PlanFeature(name, free.Included.Contains(name, StringComparer.Ordinal))));
    }

    // Saved before the organization existed: it belongs to an earlier one of the same name, which was deleted.
    private static PlanSubscription? OfThisOrganization(OrganizationPlanFacts facts, PlanSubscription? subscription)
    {
        return subscription?.ModifiedAt < facts.CreatedAt ? PlanSubscription.None : subscription;
    }

    private static bool IsWithoutDefinition(PlanCatalog catalog, PlanSubscription subscription, DateTimeOffset now)
    {
        return subscription.Plan is { } name && catalog.Find(name) is null && !HasPassed(subscription.ExpiresAt, now);
    }

    // When a feature that the organization doesn't have ended: the latest time that any trace of it gives, so a doubt is
    // never at the cost of a machine that runs. Never before the plans were introduced or the organization was created,
    // which is also the answer without a trace.
    // assignedAt: the last change of the document that assigns the plan; expired: the ends it states for the feature.
    private DateTimeOffset GetEnd(
        OrganizationPlanFacts facts,
        string feature,
        DateTimeOffset changedAt,
        DateTimeOffset? assignedAt,
        DateTimeOffset now,
        params ReadOnlySpan<DateTimeOffset?> expired)
    {
        DateTimeOffset? endedAt = Latest(_introducedAt, facts.CreatedAt);

        foreach (var end in expired)
        {
            if (HasPassed(end, now))
            {
                endedAt = Latest(endedAt, end);
            }
        }

        if (facts.Record is { } record)
        {
            endedAt = Latest(endedAt, GetTime(record.EndedAt, feature));

            if (record.Features?.Contains(feature, StringComparer.Ordinal) == true)
            {
                // It had an end and reached it, or somebody took it away before.
                var end = GetTime(record.ExpiresAt, feature);
                endedAt = Latest(endedAt, HasPassed(end, now) ? end : changedAt);

                // The document states another end now, so the feature may have gone on after the one that is recorded.
                if (HasPassed(end, now) && !expired.Contains(end) && assignedAt > record.SeenAt && HasPassed(assignedAt, now))
                {
                    endedAt = Latest(endedAt, assignedAt);
                }
            }
        }
        else
        {
            // Nothing was recorded yet, so what the organization had before its type or its plan changed isn't known.
            foreach (var time in new[] { facts.TypeChangedAt, assignedAt })
            {
                if (HasPassed(time, now))
                {
                    endedAt = Latest(endedAt, time);
                }
            }
        }

        return endedAt!.Value;
    }

    // When what the organization has changed since it was recorded: the latest change of a document or of its type. A
    // document that is gone doesn't say when, so that is now, whatever else changed before.
    private static DateTimeOffset GetChangeTime(OrganizationPlanFacts facts, PlanCatalog catalog, PlanSubscription subscription, DateTimeOffset now)
    {
        if (facts.Record is not { } record)
        {
            return now;
        }

        if (subscription.ModifiedAt is null && HadMoreThanFree(record, catalog))
        {
            return now;
        }

        DateTimeOffset? changedAt = null;

        foreach (var time in new[] { catalog.ModifiedAt, subscription.ModifiedAt, facts.TypeChangedAt })
        {
            if (time > record.SeenAt && time <= now)
            {
                changedAt = Latest(changedAt, time);
            }
        }

        return changedAt ?? now;
    }

    // Whether something was assigned to the organization when it was recorded.
    private static bool HadMoreThanFree(OrganizationPlanRecord record, PlanCatalog catalog)
    {
        return catalog.Find(record.Plan) is not { IsFree: true } plan
            || record.Features?.Any(feature => !plan.Included.Contains(feature, StringComparer.Ordinal)) == true;
    }

    private static bool HasPassed(DateTimeOffset? end, DateTimeOffset now) => end is { } time && time <= now;

    private static DateTimeOffset? GetTime(IReadOnlyDictionary<string, DateTimeOffset>? times, string feature)
    {
        return times is not null && times.TryGetValue(feature, out var time) ? time : null;
    }

    // Null is no end at all, later than any.
    private static DateTimeOffset? LaterEnd(DateTimeOffset? left, DateTimeOffset? right)
    {
        return left is null || right is null ? null : left > right ? left : right;
    }

    // Null is no time at all, earlier than any.
    private static DateTimeOffset? Latest(DateTimeOffset? left, DateTimeOffset? right)
    {
        return left is null ? right : right is null || left >= right ? left : right;
    }
}
