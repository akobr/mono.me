using System;
using System.Collections.Generic;
using _42.Platform.Storyteller.Entities.ChangeEvents;

namespace _42.Platform.Storyteller.ChangeEvents;

// What the change records of one operation's batches share: the organization, project and view it writes in, its actor,
// and the recorder. Only with change events on: For gives none when they are off, and a batch plan without a context
// writes no records.
internal sealed record class ChangeContext(
    string Organization,
    string Project,
    string View,
    ChangeActor? Actor,
    ChangeRecorder Recorder)
{
    public static ChangeContext? For(ChangeRecorder? recorder, FullKey key, AuditActor? actor)
    {
        return For(recorder, key.OrganizationName, key.ProjectName, key.ViewName, actor);
    }

    public static ChangeContext? For(ChangeRecorder? recorder, string organization, string project, string view, AuditActor? actor)
    {
        return recorder is { IsEnabled: true }
            ? new ChangeContext(organization, project, view, ChangeActor.From(actor), recorder)
            : null;
    }

    // The record of the entries in the partition of their batch; null without entries.
    public ChangeRecordEntity? CreateRecord(string partitionKey, IReadOnlyList<ChangeEntry> entries)
    {
        return Recorder.Create(Organization, partitionKey, Project, View, entries, Actor);
    }

    // The size of a record of the partition without its entries (ChangeRecorder.EstimateEnvelopeBytes).
    public long EstimateEnvelopeBytes(string partitionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        return Recorder.EstimateEnvelopeBytes(Organization, partitionKey, Project, View, Actor);
    }
}
