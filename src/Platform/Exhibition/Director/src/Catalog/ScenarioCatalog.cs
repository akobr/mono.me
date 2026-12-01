namespace _42.Platform.Exhibition.Director.Catalog;

// The scenarios that the Director can play, and the baseline of the stage. It is data: one file per scenario, checked
// as a whole before the service takes a request.
public sealed class ScenarioCatalog
{
    // Writes that are applied only, before the catalog is restored.
    public const string BaselineFileName = "_baseline.json";

    // The ids of the scenarios in the order the SPA shows them; the first one is what the wizard plays.
    public const string OrderFileName = "_order.json";

    // A change stays on the shared stage for two minutes at most.
    public const int MaxHoldSeconds = 120;

    // The type names of the exhibition's project, and KeyValue for a pair.
    public static readonly IReadOnlyList<string> Levels = ["Solution", "Company", "Application", "Department", "AppUsage", "Job", "JobInstance", "KeyValue"];

    // The applications an effect can name.
    public static readonly IReadOnlyList<string> Apps = ["cad", "crm", "hr", "social"];

    private const string SpecialFilePrefix = "_";
    private const string FileExtension = ".json";

    private readonly Dictionary<string, Scenario> _byId;

    private ScenarioCatalog(IReadOnlyList<Scenario> scenarios, IReadOnlyList<BaselineWrite> baseline)
    {
        Scenarios = scenarios;
        Baseline = baseline;
        _byId = scenarios.ToDictionary(scenario => scenario.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<Scenario> Scenarios { get; }

    public IReadOnlyList<BaselineWrite> Baseline { get; }

    // Throws ScenarioCatalogException with the file and the rule when the files are not a catalog.
    public static ScenarioCatalog Load(IEnumerable<ScenarioFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var all = files.ToList();
        var sameName = all.GroupBy(file => file.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);

        if (sameName is not null)
        {
            throw new ScenarioCatalogException(sameName.Key, "the file is there twice.");
        }

        var baseline = ScenarioReader.ReadBaseline(Find(all, BaselineFileName));
        var order = ScenarioReader.ReadOrder(Find(all, OrderFileName));
        var scenarios = new Dictionary<string, Scenario>(StringComparer.Ordinal);

        foreach (var file in all.Where(file => !IsSpecial(file.Name)))
        {
            if (file.Name.StartsWith(SpecialFilePrefix, StringComparison.Ordinal) || !file.Name.EndsWith(FileExtension, StringComparison.Ordinal))
            {
                throw new ScenarioCatalogException(file.Name, "is not a file of the catalog: a scenario is {id}.json.");
            }

            var scenario = ScenarioReader.ReadScenario(file);

            if (!scenarios.TryAdd(scenario.Id, scenario))
            {
                throw new ScenarioCatalogException(file.Name, $"the id '{scenario.Id}' is taken by another scenario.");
            }
        }

        var missing = scenarios.Keys.Where(id => !order.Contains(id, StringComparer.Ordinal)).Order(StringComparer.Ordinal).ToList();

        if (missing.Count > 0)
        {
            throw new ScenarioCatalogException(OrderFileName, $"does not list the scenario {string.Join(", ", missing)}.");
        }

        var unknown = order.FirstOrDefault(id => !scenarios.ContainsKey(id));

        if (unknown is not null)
        {
            throw new ScenarioCatalogException(OrderFileName, $"lists '{unknown}', which has no file {unknown}{FileExtension}.");
        }

        return new ScenarioCatalog(order.Select(id => scenarios[id]).ToList(), baseline);
    }

    public Scenario? Find(string id)
    {
        return id is not null && _byId.TryGetValue(id, out var scenario) ? scenario : null;
    }

    private static ScenarioFile Find(List<ScenarioFile> files, string name)
    {
        return files.FirstOrDefault(file => string.Equals(file.Name, name, StringComparison.Ordinal))
            ?? throw new ScenarioCatalogException(name, "the file is missing.");
    }

    private static bool IsSpecial(string name)
    {
        return name is BaselineFileName or OrderFileName;
    }
}
