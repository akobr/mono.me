namespace _42.Platform.Storyteller.Annotating;

// Views stay implicit for writes: any view name can hold data. The registry adds descriptions and lets
// clients list the views of a project without scanning it.
public interface IViewService
{
    // Registered views and "default". With discover, also views found in the project's data. Deleted views are left
    // out, unless includeDeleted adds them with their Deletion.
    Task<IReadOnlyList<View>> GetViewsAsync(string organization, string project, bool discover, bool includeDeleted = false);

    Task<View> CreateViewAsync(string organization, string project, ViewCreate model, AuditActor actor);

    // Updates the description, and registers the view when it is not registered yet.
    Task<View> UpdateViewAsync(string organization, string project, string view, ViewUpdate model, AuditActor actor);
}
