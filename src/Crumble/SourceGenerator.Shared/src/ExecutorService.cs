namespace _42.Crumble.SourceGenerator;

/// <summary>A service in the constructor of each generated executor.</summary>
/// <param name="Type">The type, fully qualified.</param>
/// <param name="Name">The name of the parameter.</param>
internal sealed record ExecutorService(string Type, string Name)
{
    /// <summary>
    /// The field with the service. The members of an executor are the crumbs of the user, which can have any name. C#
    /// reserves names with two consecutive underscores for generated code, so only these cannot be the name of a crumb.
    /// </summary>
    public string Field => $"__{Name}";
}
