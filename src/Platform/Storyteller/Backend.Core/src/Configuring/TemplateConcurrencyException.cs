namespace _42.Platform.Storyteller.Configuring;

// A write, delete or restore of a template that lost to concurrent changes on every retry. The message reaches the client.
public class TemplateConcurrencyException(string project, string view, string annotationType, int retries)
    : Exception($"Failed to change the template for {annotationType} in project '{project}' and view '{view}' after multiple retries ({retries}) due to concurrent modifications.")
{
    public string Project { get; } = project;

    public string View { get; } = view;

    public string AnnotationType { get; } = annotationType;
}
