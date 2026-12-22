using _42.Crumble.SourceGenerator.Flow;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>An editor runs the generator on nearly every change, so an unrelated change must reuse what was computed.</summary>
public class IncrementalTests
{
    private const string CrumbFile =
        """
        using _42.Crumble;

        namespace Shop;

        public class Crumbs
        {
            [Crumb] public void Work() { }
        }
        """;

    private const string PlainFile =
        """
        namespace Shop;

        public class Plain { }
        """;

    [Fact]
    public void Changing_a_file_without_crumbs_reuses_the_crumbs()
    {
        var run = RunWithChange(("C:/plain.cs", PlainFile, "namespace Shop;\n\npublic class Changed { }\n"));

        // no item of the file with crumbs was computed again, and the changed file has no crumbs to produce
        run.Outputs(GrainSourceGenerator.FilesTrackingName).ShouldAllBe(static reason =>
            reason == IncrementalStepRunReason.Cached || reason == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void A_change_that_does_not_touch_a_crumb_leaves_the_model_equal()
    {
        var run = RunWithChange(("C:/crumbs.cs", CrumbFile, CrumbFile + "\n// a comment\n"));

        run.Outputs(GrainSourceGenerator.FilesTrackingName).ShouldNotBeEmpty();
        run.Outputs(GrainSourceGenerator.FilesTrackingName).ShouldNotContain(IncrementalStepRunReason.Modified);
    }

    [Fact]
    public void A_new_crumb_changes_the_model()
    {
        var changed = CrumbFile.Replace("[Crumb] public void Work() { }", "[Crumb] public void Work() { }\n    [Crumb] public void More() { }", StringComparison.Ordinal);

        var run = RunWithChange(("C:/crumbs.cs", CrumbFile, changed));

        run.Outputs(GrainSourceGenerator.FilesTrackingName).ShouldContain(IncrementalStepRunReason.Modified);
        run.Result.GeneratedTrees.Select(static tree => tree.ToString()).ShouldContain(static text => text.Contains("ICrumbsMoreGrain", StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_the_compilation_reuses_the_crumbs_when_a_file_without_crumbs_changes()
    {
        var run = RunWithChange(("C:/plain.cs", PlainFile, "namespace Shop;\n\npublic class Changed { }\n"), readsCompilation: true);

        run.Outputs(GrainSourceGenerator.CompilationFilesTrackingName).ShouldNotBeEmpty();
        run.Outputs(GrainSourceGenerator.CompilationFilesTrackingName).ShouldAllBe(static reason =>
            reason == IncrementalStepRunReason.Cached || reason == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void Reading_the_compilation_finds_a_new_crumb()
    {
        var changed = CrumbFile.Replace("[Crumb] public void Work() { }", "[Crumb] public void Work() { }\n    [Crumb] public void More() { }", StringComparison.Ordinal);

        var run = RunWithChange(("C:/crumbs.cs", CrumbFile, changed), readsCompilation: true);

        run.Outputs(GrainSourceGenerator.CompilationFilesTrackingName).ShouldContain(IncrementalStepRunReason.Modified);
        run.Result.GeneratedTrees.Select(static tree => tree.ToString()).ShouldContain(static text => text.Contains("ICrumbsMoreGrain", StringComparison.Ordinal));
    }

    [Fact]
    public void Changing_a_file_without_calls_of_crumbs_reuses_the_calls()
    {
        const string Caller =
            """
            using System.Threading.Tasks;
            using _42.Crumble;

            namespace Shop;

            public class Caller { public Task Call(IFlowClient flow) => flow.ExecuteCrumbAsync(new Crumbs().Work); }
            """;

        var run = RunWithChange(("C:/plain.cs", PlainFile, "namespace Shop;\n\npublic class Changed { }\n"), more: [("C:/caller.cs", Caller)]);

        run.Outputs(GrainSourceGenerator.FlowCallsTrackingName).ShouldHaveSingleItem().ShouldBeOneOf(IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged);
        run.Result.GeneratedTrees.ShouldContain(static tree => tree.FilePath.EndsWith(FlowInterceptorEmitter.HintName, StringComparison.Ordinal));
        run.Outputs("SourceOutput").ShouldAllBe(static reason => reason == IncrementalStepRunReason.Cached || reason == IncrementalStepRunReason.Unchanged);
    }

    [Fact]
    public void The_output_does_not_depend_on_the_order_of_the_files_and_is_repeatable()
    {
        const string Other =
            """
            using _42.Crumble;

            namespace Shop.Other;

            public class OtherCrumbs { [Crumb] public void Work() { } }
            """;

        var first = GeneratorRunner.Run(CrumbFile, Other);
        var again = GeneratorRunner.Run(CrumbFile, Other);
        var reversed = GeneratorRunner.Run(Other, CrumbFile);

        var firstTexts = Texts(first);
        again.CrumbleSources.Count.ShouldBe(first.CrumbleSources.Count);
        Texts(again).ShouldBe(firstTexts);
        Texts(reversed).ShouldBe(firstTexts);
    }

    private static string[] Texts(GeneratorOutcome outcome)
    {
        return outcome.CrumbleSources
            .OrderBy(static source => source.HintName, StringComparer.Ordinal)
            .Select(static source => $"{source.HintName}:{source.SourceText}")
            .ToArray();
    }

    private static TrackedRun RunWithChange((string Path, string Before, string After) change, bool readsCompilation = false, params (string Path, string Text)[] more)
    {
        var parseOptions = GeneratorRunner.ParseOptions;
        var unchanged = change.Path == "C:/plain.cs" ? ("C:/crumbs.cs", CrumbFile) : ("C:/plain.cs", PlainFile);
        var before = new InMemoryText(change.Path, change.Before);
        var other = new InMemoryText(unchanged.Item1, unchanged.Item2);

        var compilation = GeneratorRunner.CreateCompilation(parseOptions, [(change.Path, change.Before), unchanged, .. more]);
        AdditionalText[] additionalTexts = readsCompilation ? [GeneratorRunner.ReadsCompilationMarker] : [before, other, .. more.Select(static file => new InMemoryText(file.Path, file.Text))];
        var driver = GeneratorRunner.CreateDriver(usePreCompilationPhase: true, additionalTexts, parseOptions);
        driver = driver.RunGenerators(compilation);

        if (!readsCompilation)
        {
            driver = driver.ReplaceAdditionalText(before, new InMemoryText(change.Path, change.After));
        }

        // only the changed tree is new, like in an editor
        var changedCompilation = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees[0],
            CSharpSyntaxTree.ParseText(change.After, parseOptions, change.Path));
        driver = driver.RunGenerators(changedCompilation);

        return new TrackedRun(driver.GetRunResult());
    }

    private sealed class TrackedRun(GeneratorDriverRunResult result)
    {
        public GeneratorDriverRunResult Result => result;

        public IReadOnlyList<IncrementalStepRunReason> Outputs(string stepName)
        {
            return result.Results[0].TrackedSteps[stepName]
                .SelectMany(static step => step.Outputs)
                .Select(static output => output.Reason)
                .ToArray();
        }
    }
}
