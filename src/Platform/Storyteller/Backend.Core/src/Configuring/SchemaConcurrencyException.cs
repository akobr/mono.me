namespace _42.Platform.Storyteller.Configuring;

// A write, delete or restore of a schema that lost to concurrent changes on every retry. The message reaches the client,
// so the schema is named by what it applies to (exe, rst.payments, exe under rst.payments), never by the id of its item.
public class SchemaConcurrencyException(string project, string view, string subject, int retries)
    : Exception($"Failed to change the schema for {subject} in project '{project}' and view '{view}' after multiple retries ({retries}) due to concurrent modifications.")
{
    public string Project { get; } = project;

    public string View { get; } = view;

    public string Subject { get; } = subject;
}
