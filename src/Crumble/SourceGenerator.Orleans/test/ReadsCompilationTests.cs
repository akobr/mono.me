using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>
/// Rider hides a source file from every generator when the file is also an additional file. For its code analysis the
/// targets file therefore passes only a marker, and the generator reads the crumbs from the compilation.
/// </summary>
public class ReadsCompilationTests
{
    private const string CrumbsNextToAHandWrittenGrain =
        """
        using System.Threading.Tasks;
        using _42.Crumble;
        using Orleans;

        namespace Shop;

        [GenerateSerializer]
        public record Order([property: Id(0)] string Id);

        public interface IHandWrittenGrain : IGrainWithStringKey
        {
            Task Ping();
        }

        public class ChainedCrumbs(IChainedCrumbsExecutor executor)
        {
            [Crumb] public Task<Order> First(Order order) => executor.Second(order);
            [Crumb] public Task<Order> Second(Order order) => Task.FromResult(order);
        }
        """;

    // Rider has the pre-compilation phase from 2026.3, and must get the same in both cases.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Crumbs_resolve_and_the_orleans_generator_keeps_working_for_the_rest(bool usePreCompilationPhase)
    {
        var outcome = Run(usePreCompilationPhase, CrumbsNextToAHandWrittenGrain);

        outcome.CrumbleException.ShouldBeNull();
        outcome.Errors.ShouldBeEmpty();
        outcome.GeneratorDiagnosticIds.ShouldBeEmpty();
        outcome.ProxyNames.ShouldHaveSingleItem().ShouldContain("IHandWrittenGrain");
        outcome.OrleansSources.ShouldContain(static source => source.HintName.Contains(".orleans.ser.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_generated_code_is_the_same_as_in_a_build()
    {
        var build = GeneratorRunner.Run(CrumbsNextToAHandWrittenGrain);
        var editor = Run(usePreCompilationPhase: true, CrumbsNextToAHandWrittenGrain);

        Texts(editor).ShouldNotBeEmpty();
        Texts(editor).ShouldBe(Texts(build));
    }

    [Theory]
    [InlineData("CRUMB0002", "public class CrumbAttribute : System.Attribute { } public class Crumbs { [Crumb] public void Work() { } }")]
    [InlineData("CRUMB0003", "public class Crumbs { [_42.Crumble.Crumb] public void Work(int first, int second) { } }")]
    public void Crumbs_are_still_validated(string expectedId, string source)
    {
        Run(usePreCompilationPhase: true, $"namespace Shop; {source}").GeneratorDiagnosticIds.ShouldBe([expectedId]);
    }

    private static GeneratorOutcome Run(bool usePreCompilationPhase, string source)
    {
        return GeneratorRunner.Run(
            new GeneratorRunOptions { ReadsCompilation = true, UsePreCompilationPhase = usePreCompilationPhase },
            source);
    }

    private static string[] Texts(GeneratorOutcome outcome)
    {
        return outcome.CrumbleSources
            .OrderBy(static source => source.HintName, StringComparer.Ordinal)
            .Select(static source => $"{source.HintName}:{source.SourceText}")
            .ToArray();
    }
}
