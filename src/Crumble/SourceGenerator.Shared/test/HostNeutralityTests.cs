using System.IO.Abstractions;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>A class with crumbs and events needs only the host that it runs on, and this one is not Orleans.</summary>
public class HostNeutralityTests
{
    private static readonly IFileSystem Files = new FileSystem();

    [Fact]
    public void No_assembly_of_orleans_comes_with_the_crumbs()
    {
        var assemblies = Files.Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(static path => Files.Path.GetFileName(path)).ToList();

        assemblies.ShouldContain("42.Crumble.Runtime.Core.dll");
        assemblies.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase));
    }
}
