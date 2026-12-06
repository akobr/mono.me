namespace _42.Platform.Storyteller.ChangeEvents;

// Which cursor: the one of a webhook and a view, or the Event Grid cursor of a view.
public sealed record class ChangeEventCursorKey
{
    private ChangeEventCursorKey(string organization, string project, string view, ChangeEventSink sink, string? webhookId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);

        Organization = organization;
        Project = project;
        View = view;
        Sink = sink;
        WebhookId = webhookId;
    }

    public string Organization { get; }

    public string Project { get; }

    public string View { get; }

    public ChangeEventSink Sink { get; }

    // Only for ChangeEventSink.Webhook.
    public string? WebhookId { get; }

    public static ChangeEventCursorKey Webhook(string organization, string project, string webhookId, string view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        return new ChangeEventCursorKey(organization, project, view, ChangeEventSink.Webhook, webhookId);
    }

    public static ChangeEventCursorKey EventGrid(string organization, string project, string view)
    {
        return new ChangeEventCursorKey(organization, project, view, ChangeEventSink.EventGrid, null);
    }

    public override string ToString()
    {
        return Sink == ChangeEventSink.Webhook
            ? $"{Organization}/{Project}/{View} webhook {WebhookId}"
            : $"{Organization}/{Project}/{View} {Sink}";
    }
}
