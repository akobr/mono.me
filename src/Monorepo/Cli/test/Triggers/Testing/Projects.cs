namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// The content of project files.
/// </summary>
internal static class Projects
{
    /// <summary>
    /// Creates a project file with references, written with backslashes as Visual Studio does.
    /// </summary>
    public static string Referencing(params string[] references)
    {
        return Containing(references.Select(reference => $"""<ProjectReference Include="{reference.Replace('/', '\\')}" />"""));
    }

    public static string Containing(params IEnumerable<string> items)
    {
        return $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    {string.Join(Environment.NewLine, items)}
                  </ItemGroup>
                </Project>
                """;
    }
}
