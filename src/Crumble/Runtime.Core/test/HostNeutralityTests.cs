using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

/// <summary>What is in <c>Runtime.Core</c> and below it is for each host, so nothing of one host may come with it.</summary>
public class HostNeutralityTests
{
    [Fact]
    public void No_assembly_of_orleans_comes_with_the_runtime()
    {
        var assemblies = Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(static path => Path.GetFileName(path)!).ToList();

        assemblies.ShouldContain("42.Crumble.Runtime.Core.dll");
        assemblies.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase));
    }
}
