namespace _42.Platform.Automation.Shared.Steps;

// How a surface creates a project: the admin UI's organization overview, or sform account points create.
public interface IProjectCreator
{
    // Returns when the project can be used; throws when the surface did not create it.
    Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken);
}
