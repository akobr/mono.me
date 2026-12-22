namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs whose class cannot be created, because nothing registers the service it needs.</summary>
public class IncompleteCrumbs(IncompleteCrumbs.IMissingService service)
{
    public interface IMissingService;

    [Crumb]
    public string? Work() => service.ToString();
}
