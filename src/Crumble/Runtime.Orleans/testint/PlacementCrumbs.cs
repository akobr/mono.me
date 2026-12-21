using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public class PlacementCrumbs(ILocalSiloDetails silo)
{
    [Crumb(IsSingleAndSynchronized = true)]
    public string WhereAmI() => silo.SiloAddress.ToString();
}
