using System.IO.Abstractions;
using System.Reflection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

/// <summary>What is in <c>Runtime.Core</c> and below it is for each host, so nothing of one host may come with it.</summary>
public class HostNeutralityTests
{
    private static readonly IFileSystem Files = new FileSystem();

    [Fact]
    public void No_assembly_of_orleans_comes_with_the_runtime()
    {
        var assemblies = Files.Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(static path => Files.Path.GetFileName(path)).ToList();

        assemblies.ShouldContain("42.Crumble.Runtime.Core.dll");
        assemblies.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A package with <c>PrivateAssets="all"</c> does not come along, so only the reference shows it.</summary>
    [Fact]
    public void No_assembly_of_crumble_references_orleans()
    {
        var references = Files.Directory.GetFiles(AppContext.BaseDirectory, "42.Crumble.*.dll")
            .Where(static path => !path.EndsWith("UnitTests.dll", StringComparison.Ordinal))
            .SelectMany(static path => Assembly.Load(AssemblyName.GetAssemblyName(path)).GetReferencedAssemblies())
            .Select(static reference => reference.Name!)
            .ToList();

        references.ShouldContain("42.Crumble.Abstractions");
        references.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase));
    }
}
