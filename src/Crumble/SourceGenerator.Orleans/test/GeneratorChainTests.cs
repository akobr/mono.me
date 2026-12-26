using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>The problem the pre-compilation phase solves: the Orleans generator has to see the generated grains.</summary>
public class GeneratorChainTests
{
    private const string AllShapes =
        """
        using System.Threading.Tasks;
        using _42.Crumble;

        namespace Shop;

        public class Crumbs
        {
            [Crumb] public void NoInputNoOutput() { }
            [Crumb] public void InputNoOutput(int input) { }
            [Crumb] public string NoInputOutput() => "";
            [Crumb] public string InputOutput(string input) => input;
            [Crumb] public Task AsyncNoInputNoOutput() => Task.CompletedTask;
            [Crumb] public Task AsyncInputNoOutput(int input) => Task.CompletedTask;
            [Crumb] public Task<string> AsyncNoInputOutput() => Task.FromResult("");
            [Crumb] public Task<string> AsyncInputOutput(string input) => Task.FromResult(input);
            [Crumb] public ValueTask ValueNoInputNoOutput() => ValueTask.CompletedTask;
            [Crumb] public ValueTask<string> ValueInputOutput(string input) => ValueTask.FromResult(input);
            [Crumb(IsSingleAndSynchronized = true)] public void Single() { }
        }
        """;

    [Fact]
    public void Every_crumb_shape_compiles_and_gets_an_orleans_proxy()
    {
        var outcome = GeneratorRunner.Run(AllShapes);

        outcome.Errors.ShouldBeEmpty();
        outcome.ProxyNames.Count().ShouldBe(11);
        outcome.ProxyNames.ShouldContain(name => name.Contains("ICrumbsInputOutputGrain", StringComparison.Ordinal));
    }

    [Fact]
    public void Orleans_registers_the_generated_interfaces_and_implementations()
    {
        var outcome = GeneratorRunner.Run(AllShapes);

        var metadata = string.Join("\n", outcome.OrleansSources
            .Where(static source => source.HintName.Contains("metadata", StringComparison.Ordinal))
            .Select(static source => source.SourceText.ToString()));

        metadata.ShouldContain("AddInterfaceProxy");
        metadata.ShouldContain("AddInterface(typeof(global::Shop.ICrumbsInputOutputGrain))");
        metadata.ShouldContain("AddInterfaceImplementation(typeof(global::Shop.CrumbsInputOutputGrain))");
    }

    [Fact]
    public void Generated_code_has_no_warnings_with_nullable_enabled()
    {
        GeneratorRunner.Run(AllShapes).WarningsInGeneratedCrumbs.ShouldBeEmpty();
    }

    /// <summary>
    /// A crumb that returns no task blocks while it waits, so it must not hold the turn of its grain. The parts of a crumb
    /// that returns one never run at the same time, which only the turns of the grain ensure.
    /// </summary>
    [Fact]
    public void Only_the_crumbs_that_return_no_task_run_on_the_thread_pool()
    {
        var grains = GeneratorRunner.Run(AllShapes).CrumbleText("Crumbs.Shop.Crumbs")
            .Split("public class Crumbs")
            .Skip(1)
            .ToLookup(
                static grain => grain.Contains(".Task.Run(", StringComparison.Ordinal),
                static grain => grain[..grain.IndexOf("Grain(", StringComparison.Ordinal)]);

        grains[true].ShouldBe(["NoInputNoOutput", "InputNoOutput", "NoInputOutput", "InputOutput", "Single"], ignoreOrder: true);
        grains[false].ShouldBe(["AsyncNoInputNoOutput", "AsyncInputNoOutput", "AsyncNoInputOutput", "AsyncInputOutput", "ValueNoInputNoOutput", "ValueInputOutput"], ignoreOrder: true);
    }

    [Fact]
    public void Crumbs_can_use_the_generated_executor_in_their_constructor()
    {
        var outcome = GeneratorRunner.Run(
            """
            using System.Threading.Tasks;
            using _42.Crumble;

            namespace Shop;

            public class ChainedCrumbs(IChainedCrumbsExecutor executor)
            {
                [Crumb] public Task<string> First() => executor.Second();
                [Crumb] public Task<string> Second() => Task.FromResult("second");
            }
            """);

        outcome.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void A_serializable_model_in_the_same_project_gets_a_serializer_and_a_proxy_for_its_crumb()
    {
        var outcome = GeneratorRunner.Run(
            """
            using _42.Crumble;
            using Orleans;

            namespace Shop;

            [GenerateSerializer]
            public record Order([property: Id(0)] string Id);

            public class OrderCrumbs
            {
                [Crumb] public Order Echo(Order order) => order;
            }
            """);

        outcome.Errors.ShouldBeEmpty();
        outcome.GeneratorDiagnosticIds.ShouldBeEmpty();
        outcome.OrleansSources.ShouldContain(static source => source.HintName.Contains(".orleans.ser.", StringComparison.Ordinal));
        outcome.ProxyNames.ShouldHaveSingleItem();
    }

    [Fact]
    public void Without_the_pre_compilation_phase_the_declarations_stay_usable_and_the_missing_proxies_are_reported()
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { UsePreCompilationPhase = false },
            """
            using System.Threading.Tasks;
            using _42.Crumble;

            namespace Shop;

            public class ChainedCrumbs(IChainedCrumbsExecutor executor)
            {
                [Crumb] public Task<string> First() => executor.Second();
                [Crumb] public Task<string> Second() => Task.FromResult("second");
            }
            """);

        // This is what an editor with its own Roslyn gets: code analysis works, but Orleans has not seen the grains.
        outcome.Errors.ShouldBeEmpty();
        outcome.CrumbleException.ShouldBeNull();
        outcome.ProxyNames.ShouldBeEmpty();
        outcome.GeneratorDiagnosticIds.ShouldBe(["CRUMB0009"]);
    }

    [Fact]
    public void Without_the_pre_compilation_phase_the_reader_and_the_semantic_model_are_not_compared()
    {
        // Such a host may hide a source file that is also an additional file: the compiler then finds no crumbs, like here.
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { UsePreCompilationPhase = false },
            """
            using System;

            namespace Shop;

            public class CrumbAttribute : Attribute { }

            public class Crumbs { [Crumb] public void Work() { } }
            """);

        outcome.GeneratorDiagnosticIds.ShouldBe(["CRUMB0009"]);
    }

    [Fact]
    public void A_project_without_the_sources_as_additional_files_is_told_what_is_missing()
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { IncludeSourcesAsAdditionalFiles = false },
            """
            using _42.Crumble;

            namespace Shop;

            public class Crumbs
            {
                [Crumb] public void Work() { }
            }
            """);

        outcome.GeneratorDiagnosticIds.ShouldBe(["CRUMB0001"]);
    }
}
