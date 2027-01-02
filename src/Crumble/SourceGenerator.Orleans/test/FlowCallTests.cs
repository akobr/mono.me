using System.Reflection;
using Microsoft.CodeAnalysis;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>
/// The calls of the flow client that name a crumb by a delegate. The accepted ones are compiled and run, so a test sees
/// which call by key really takes their place.
/// </summary>
public class FlowCallTests
{
    private const string Crumbs =
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using _42.Crumble;

        namespace Shop;

        public class ShopCrumbs
        {
            [Crumb(Key = "ping")] public void Ping() { }
            [Crumb(Key = "save")] public Task Save(string input) => Task.CompletedTask;
            [Crumb(Key = "count")] public int Count() => 1;
            [Crumb(Key = "length")] public Task<int> Length(string input) => Task.FromResult(input.Length);
            [Crumb(Key = "pair")] public (int First, string Second) Pair() => default;
            [Crumb(Key = "name")] public string Name() => "";
            [Crumb(Key = "saveAll")] public void SaveAll(IEnumerable<string> input) { }
            [Crumb(Key = "echo")] public string Echo(string input) => input;
            [Crumb(Key = "long")] public void Long(long input) { }
            [Crumb(Key = "a \"b\" \\ é")] public void Quoted() { }
            [Crumb] public void Unnamed() { }
            public string Echo(int input) => "";
            public void Plain() { }
        }

        public class DerivedCrumbs : ShopCrumbs
        {
        }

        """;

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Ping)", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, \"a\")", "Execute<String>(save, a)")]
    [InlineData("flow.ExecuteCrumbAsync<int>(crumbs.Count)", "Execute<Int32>(count)")]
    [InlineData("flow.ExecuteCrumbAsync<string, int>(crumbs.Length, \"a\")", "Execute<String, Int32>(length, a)")]
    [InlineData("flow.StartCrumbAsync(crumbs.Ping)", "Start(ping)")]
    [InlineData("flow.StartCrumbAsync(crumbs.Save, \"a\")", "Start<String>(save, a)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Unnamed)", "Execute(ShopCrumbs.Unnamed.60da93bc)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Quoted)", "Execute(a \"b\" \\ é)")]
    public void Each_form_becomes_the_call_by_key(string call, string expected) => CallsOf(call).ShouldBe([expected]);

    [Theory]
    [InlineData("FlowClientCrumbExtensions.ExecuteCrumbAsync(flow, crumbs.Ping)", "Execute(ping)")]
    [InlineData("flow?.ExecuteCrumbAsync(crumbs.Ping)!", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync(input: \"a\", crumb: crumbs.Save)", "Execute<String>(save, a)")]
    [InlineData("FlowClientCrumbExtensions.ExecuteCrumbAsync(crumb: crumbs.Ping, flow: flow)", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync((crumbs.Ping))", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs!.Ping)", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync(new ShopCrumbs().Ping)", "Execute(ping)")]
    [InlineData("flow.ExecuteCrumbAsync((Func<string, string>)crumbs.Echo, \"a\")", "Execute<String>(echo, a)")]
    [InlineData("flow.ExecuteCrumbAsync(new Func<string, string>(crumbs.Echo), \"a\")", "Execute<String>(echo, a)")]
    [InlineData("flow.ExecuteCrumbAsync(new DerivedCrumbs().Ping)", "Execute(ping)")]
    [InlineData("flow.@ExecuteCrumbAsync(crumbs.@Ping)", "Execute(ping)")]
    public void The_way_a_call_is_written_does_not_matter(string call, string expected) => CallsOf(call).ShouldBe([expected]);

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Count)", "Execute(count)")]
    [InlineData("flow.StartCrumbAsync(crumbs.Length, \"a\")", "Start<String>(length, a)")]
    public void An_output_may_be_ignored(string call, string expected) => CallsOf(call).ShouldBe([expected]);

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync<(int, string)>(crumbs.Pair)", "Execute<ValueTuple`2>(pair)")]
    [InlineData("flow.ExecuteCrumbAsync<(int Other, string? Names)>(crumbs.Pair)", "Execute<ValueTuple`2>(pair)")]
    [InlineData("flow.ExecuteCrumbAsync<string?>(crumbs.Name)", "Execute<String>(name)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.SaveAll, new List<string>())", "Execute<List`1>(saveAll, System.Collections.Generic.List`1[System.String])")]
    public void Types_the_runtime_takes_as_the_same_fit(string call, string expected) => CallsOf(call).ShouldBe([expected]);

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save)", "'Shop.ShopCrumbs.Save' takes an input of the type 'string', but the call passes none")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Ping, 1)", "'Shop.ShopCrumbs.Ping' takes no input, but the call passes one of the type 'int'")]
    [InlineData("flow.StartCrumbAsync(crumbs.Save, 1)", "'Shop.ShopCrumbs.Save' takes an input of the type 'string', but the call passes one of the type 'int'")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Long, 1)", "'Shop.ShopCrumbs.Long' takes an input of the type 'long', but the call passes one of the type 'int'")]
    [InlineData("flow.ExecuteCrumbAsync<int>(crumbs.Ping)", "'Shop.ShopCrumbs.Ping' returns no output, but the call asks for one of the type 'int'")]
    [InlineData("flow.ExecuteCrumbAsync<object>(crumbs.Name)", "'Shop.ShopCrumbs.Name' returns an output of the type 'string', but the call asks for one of the type 'object'")]
    [InlineData("flow.ExecuteCrumbAsync<Task<int>>(crumbs.Count)", "returns an output of the type 'int'")]
    public Task Types_that_do_not_fit_fail_the_build(string call, string message) => ShouldFailAsync(call, "CRUMB0014", message);

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(() => { })", "'() => { }': it is not the name of a method")]
    [InlineData("flow.ExecuteCrumbAsync(variable)", "'variable': it is not the name of a method")]
    [InlineData("flow.ExecuteCrumbAsync(new Action(variable))", "it is not the name of a method")]
    [InlineData("flow.ExecuteCrumbAsync(true ? crumbs.Ping : crumbs.Unnamed)", "it is not the name of a method")]
    [InlineData("flow.ExecuteCrumbAsync((Delegate)null!)", "'(Delegate)null!': it is not the name of a method")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Plain)", "'Shop.ShopCrumbs.Plain': the method has no [Crumb] of its own")]
    [InlineData("flow.ExecuteCrumbAsync(Local)", "'Shop.Caller.Local': a local function cannot be a crumb")]
    [InlineData("flow.ExecuteCrumbAsync(\"text\".GetTypeCode)", "'System.String.GetTypeCode': the method has no [Crumb] of its own")]
    public Task An_argument_that_is_not_a_crumb_fails_the_build(string call, string message) => ShouldFailAsync(call, "CRUMB0013", message);

    [Fact]
    public async Task A_problem_is_shown_at_the_argument()
    {
        var outcome = Run("flow.ExecuteCrumbAsync<int>(crumbs.Plain)");
        var problem = (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        problem.Location.GetLineSpan().Path.ShouldBe("C:/crumbs/File0.cs");
        CallerOf("flow.ExecuteCrumbAsync<int>(crumbs.Plain)").Substring(problem.Location.SourceSpan.Start, problem.Location.SourceSpan.Length).ShouldBe("crumbs.Plain");
    }

    [Theory]
    [InlineData("flow.ExecuteCrumbAsync((Action)crumbs.Pnig)", "CS1061")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Pnig)", "CS1061")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, new Missing())", "CS0246")]
    [InlineData("flow.ExecuteCrumbAsync<Missing>(crumbs.Count)", "CS0246")]
    public async Task What_the_compiler_reports_is_not_reported_again(string call, string id)
    {
        var outcome = Run(call);

        outcome.Errors.ShouldHaveSingleItem().Id.ShouldBe(id);
        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_crumb_calls_its_own_class_and_calls_of_one_crumb_share_the_replacement()
    {
        var outcome = GeneratorRunner.Run(
            """
            using System.Threading.Tasks;
            using _42.Crumble;

            namespace Shop;

            public partial class Chain(IFlowClient flow)
            {
                [Crumb(Key = "first")]
                public async Task First()
                {
                    await flow.ExecuteCrumbAsync(Second);
                    await flow.ExecuteCrumbAsync(this.Second);
                    async Task Local() => await flow.StartCrumbAsync(Second);
                    await Local();
                }

                [Crumb(Key = "second")]
                public partial Task Second();
            }

            public partial class Chain
            {
                public partial Task Second() => Task.CompletedTask;
            }
            """);

        outcome.Errors.ShouldBeEmpty();
        outcome.WarningsInGeneratedCrumbs.ShouldBeEmpty();
        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();

        var interceptors = outcome.CrumbleText("FlowClientInterceptors");
        interceptors.Split("InterceptsLocation(").Length.ShouldBe(4);
        interceptors.Split("\"second\"").Length.ShouldBe(3);
    }

    [Fact]
    public async Task A_crumb_of_a_library_is_called_by_the_key_the_library_has()
    {
        var library = GeneratorRunner.Run(new GeneratorRunOptions { AssemblyName = "Library", IncludeOrleans = false }, Crumbs).Emit();
        var options = new GeneratorRunOptions { IncludeOrleans = false, Libraries = [MetadataReference.CreateFromImage(library)] };

        var outcome = GeneratorRunner.Run(options, CallerOf("flow.ExecuteCrumbAsync(crumbs.Unnamed)", crumbs: string.Empty));

        outcome.Errors.ShouldBeEmpty();
        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
        outcome.CrumbleText("FlowClientInterceptors").ShouldContain("flow.ExecuteCrumbAsync(\"ShopCrumbs.Unnamed.60da93bc\")");
    }

    [Fact]
    public async Task A_crumb_of_a_library_without_grains_fails_the_build()
    {
        // the library is compiled without the generator
        var library = GeneratorRunner.CreateCompilation(GeneratorRunner.ParseOptions, ("C:/library.cs", Crumbs)).WithAssemblyName("Library");
        var options = new GeneratorRunOptions { IncludeOrleans = false, Libraries = [library.ToMetadataReference()] };

        var outcome = GeneratorRunner.Run(options, CallerOf("flow.ExecuteCrumbAsync(crumbs.Unnamed)", crumbs: string.Empty));

        await ShouldBeReportedByAnalyzerAsync(outcome, "CRUMB0013", "its assembly 'Library' has no crumb with the key 'ShopCrumbs.Unnamed.60da93bc'");
    }

    [Fact]
    public void Projects_that_see_the_internals_of_each_other_do_not_clash()
    {
        const string Visible = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Crumbs\")]";
        var library = GeneratorRunner.Run(new GeneratorRunOptions { AssemblyName = "Library", IncludeOrleans = false }, Visible).Emit();
        var options = new GeneratorRunOptions { IncludeOrleans = false, Libraries = [MetadataReference.CreateFromImage(library)] };

        GeneratorRunner.Run(options, CallerOf("flow.ExecuteCrumbAsync(crumbs.Ping)")).Errors.ShouldBeEmpty();
    }

    // a generator does not see what others write, so it cannot replace anything there
    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Ping)", "CRUMB0015", "'flow.ExecuteCrumbAsync(crumbs.Ping)'")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Plain)", "CRUMB0013", "'Shop.ShopCrumbs.Plain'")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, 1)", "CRUMB0014", "'Shop.ShopCrumbs.Save'")]
    public async Task A_call_in_the_code_of_another_generator_is_reported_by_the_analyzer(string call, string id, string message)
    {
        foreach (var (hintName, header) in new[] { ("Other.g.cs", "// <auto-generated/>\n"), ("Pipeline", string.Empty) })
        {
            var outcome = GeneratorRunner.Run(
                new GeneratorRunOptions
                {
                    IncludeOrleans = false,
                    OtherGeneratorHintName = hintName,
                    OtherGeneratorSource = header + CallerOf(call, crumbs: string.Empty),
                },
                Crumbs);

            await ShouldBeReportedByAnalyzerAsync(outcome, id, message);
        }
    }

    // the call does not bind for the generator, or it binds without the types that another generator writes
    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, new Made())", "CRUMB0014", "passes one of the type 'Shop.Made'")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, new Made().Amount)", "CRUMB0014", "passes one of the type 'int'")]
    [InlineData("flow.ExecuteCrumbAsync<Made>(crumbs.Count)", "CRUMB0014", "asks for one of the type 'Shop.Made'")]
    [InlineData("flow.ExecuteCrumbAsync(new Made().Work)", "CRUMB0013", "'Shop.Made.Work': the method has no [Crumb] of its own")]
    [InlineData("flow.ExecuteCrumbAsync(new Made().Handler)", "CRUMB0013", "it is not the name of a method")]
    [InlineData("new Made().Flow.ExecuteCrumbAsync(crumbs.Plain)", "CRUMB0013", "'Shop.ShopCrumbs.Plain'")]
    [InlineData("new Made().Flow.ExecuteCrumbAsync(crumbs.Ping)", "CRUMB0015", "the members it declares")]
    public async Task A_call_that_uses_the_code_of_another_generator_is_checked_by_the_analyzer(string call, string id, string message)
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions
            {
                IncludeOrleans = false,
                OtherGeneratorSource = """
                                       namespace Shop;

                                       public class Made
                                       {
                                           public int Amount => 1;
                                           public System.Action Handler => Work;
                                           public _42.Crumble.IFlowClient Flow => null!;
                                           public void Work() { }
                                       }
                                       """,
            },
            CallerOf(call));

        await ShouldBeReportedByAnalyzerAsync(outcome, id, message);
    }

    // for the generator these types do not fit
    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(new ModelCrumbs().Draw, new Model())", "Execute<Model>(draw, Shop.Model)")]
    [InlineData("flow.ExecuteCrumbAsync(new ModelCrumbs().SaveRows, new List<Row>())", "Execute<List`1>(rows, System.Collections.Generic.List`1[Shop.Row])")]
    [InlineData("flow.ExecuteCrumbAsync<Row[]>(new ModelCrumbs().LoadRows)", "Execute<Row[]>(load)")]
    [InlineData("flow.ExecuteCrumbAsync<Row>(new ModelCrumbs().SaveRow, new Row())", "Execute<Row>(row, Shop.Row)")]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, (string)new Model().Name)", "Execute<String>(save, n)")]
    public async Task A_type_that_another_generator_completes_fits(string call, string expected)
    {
        var outcome = RunWithModels(call);

        outcome.Errors.ShouldBeEmpty();
        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
        CallsOf(outcome).ShouldBe([expected]);
    }

    [Fact]
    public async Task A_type_with_code_of_another_generator_in_it_that_does_not_fit_is_reported()
    {
        var outcome = RunWithModels("flow.ExecuteCrumbAsync(new ModelCrumbs().SaveRows, new List<int>())");

        await ShouldBeReportedByAnalyzerAsync(outcome, "CRUMB0014", "passes one of the type 'System.Collections.Generic.List<int>'");
    }

    // the generator cannot tell the type of the input, so for it the call does not bind
    [Theory]
    [InlineData("flow.ExecuteCrumbAsync(crumbs.Save, new Model().Name)")]
    [InlineData("flow.ExecuteCrumbAsync(new ModelCrumbs().SaveRow, new Row())")]
    public Task An_input_of_another_generator_needs_its_type(string call)
    {
        return ShouldBeReportedByAnalyzerAsync(RunWithModels(call), "CRUMB0015", "does not see what other generators write");
    }

    // the generator sees no interface on the model, so it finds the overload with the object
    [Fact]
    public async Task A_call_that_another_generator_turns_to_another_overload_is_reported()
    {
        var outcome = RunWithModels("flow.ExecuteCrumbAsync((Action<Model>)new ModelCrumbs().Take, new Model())");

        outcome.CrumbleText("FlowClientInterceptors").ShouldContain("(\"object\", input)");
        await ShouldBeReportedByAnalyzerAsync(outcome, "CRUMB0015", "new ModelCrumbs().Take");
    }

    [Fact]
    public async Task A_source_file_that_looks_generated_is_reported_once()
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { IncludeOrleans = false },
            $"// <auto-generated/>\n#nullable enable\n{CallerOf("flow.ExecuteCrumbAsync(crumbs.Plain)")}");

        await ShouldBeReportedByAnalyzerAsync(outcome, "CRUMB0013", "'Shop.ShopCrumbs.Plain'");
    }

    // Visual Studio runs generators only when a file is saved
    [Fact]
    public async Task A_file_that_is_not_saved_yet_has_no_errors_for_right_calls()
    {
        var outcome = Run("flow.ExecuteCrumbAsync(crumbs.Ping)").Edit(static source => $"{source}\n// more");

        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();

        // a build cannot end like this
        outcome.Errors.ShouldHaveSingleItem().Id.ShouldBe("CS9234");
    }

    [Fact]
    public async Task A_file_that_is_not_saved_yet_has_errors_for_wrong_calls()
    {
        var outcome = Run("flow.ExecuteCrumbAsync(crumbs.Ping)").Edit(static source => source.Replace("await flow.ExecuteCrumbAsync(crumbs.Ping)", "await flow.ExecuteCrumbAsync(crumbs.Plain)"));

        (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem().Id.ShouldBe("CRUMB0013");
    }

    [Theory]
    [InlineData("Use(flow.ExecuteCrumbAsync)", "'flow.ExecuteCrumbAsync'")]
    [InlineData("Use(FlowClientCrumbExtensions.ExecuteCrumbAsync)", "'FlowClientCrumbExtensions.ExecuteCrumbAsync'")]
    [InlineData("FlowClientCrumbExtensions.ExecuteCrumbAsync(flow, (Action)crumbs.Ping, (dynamic)1)", "'FlowClientCrumbExtensions.ExecuteCrumbAsync(")]
    [InlineData("FlowClientCrumbExtensions.ExecuteCrumbAsync((dynamic)flow, (Action)crumbs.Ping)", "'FlowClientCrumbExtensions.ExecuteCrumbAsync(")]
    public async Task A_method_that_is_not_called_directly_is_reported_by_the_analyzer(string call, string message)
    {
        var outcome = Run(call);

        await ShouldBeReportedByAnalyzerAsync(outcome, "CRUMB0015", message);
    }

    [Fact]
    public void Without_the_property_of_the_targets_file_the_build_fails()
    {
        var parseOptions = GeneratorRunner.ParseOptions.WithFeatures([]);
        var compilation = GeneratorRunner.CreateCompilation(parseOptions, ("C:/caller.cs", CallerOf("flow.ExecuteCrumbAsync(crumbs.Ping)")));
        var driver = GeneratorRunner.CreateDriver(usePreCompilationPhase: true, [], parseOptions, includeOrleans: false);

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);

        output.GetDiagnostics(TestContext.Current.CancellationToken).Select(static diagnostic => diagnostic.Id).ShouldContain("CS9137");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Calls_are_replaced_in_the_code_analysis_of_rider(bool usePreCompilationPhase)
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { ReadsCompilationBy = GeneratorRunner.PackageTargetsFile, UsePreCompilationPhase = usePreCompilationPhase, IncludeOrleans = false },
            CallerOf("flow.ExecuteCrumbAsync(crumbs.Ping)"));

        outcome.Errors.ShouldBeEmpty();
        CallsOf(outcome).ShouldBe(["Execute(ping)"]);
    }

    [Fact]
    public void A_project_without_calls_gets_no_replacements()
    {
        GeneratorRunner.Run(Crumbs).CrumbleText("FlowClientInterceptors").ShouldBeEmpty();
    }

    [Fact]
    public void Methods_of_the_same_name_that_are_not_of_the_flow_client_are_left_alone()
    {
        var outcome = GeneratorRunner.Run(
            """
            using System;

            namespace Shop;

            public class Other
            {
                public void ExecuteCrumbAsync(Delegate crumb) => ExecuteCrumbAsync(() => { });
            }
            """);

        outcome.Errors.ShouldBeEmpty();
        outcome.CrumbleSources.ShouldBeEmpty();
    }

    private static string CallerOf(string call, string crumbs = Crumbs)
    {
        if (crumbs.Length < 1)
        {
            crumbs = "using System;\nusing System.Threading.Tasks;\nusing _42.Crumble;\n\nnamespace Shop;\n\n";
        }

        return $$"""
                 {{crumbs}}public static class Caller
                 {
                     public static async Task Run(IFlowClient flow)
                     {
                         var crumbs = new ShopCrumbs();
                         Action variable = crumbs.Ping;
                         await {{call}};

                         [Crumb] void Local() { }
                     }

                     private static Task Use(Func<Delegate, Task> method) => Task.CompletedTask;

                     private static Task Use(Func<IFlowClient, Delegate, Task> method) => Task.CompletedTask;
                 }
                 """;
    }

    private static GeneratorOutcome Run(string call)
    {
        return GeneratorRunner.Run(new GeneratorRunOptions { IncludeOrleans = false }, CallerOf(call));
    }

    /// <summary>Another generator writes <c>Row</c> and gives <c>Model</c> its interface and its name.</summary>
    private static GeneratorOutcome RunWithModels(string call)
    {
        const string Models =
            """
            public interface IModel { }

            public partial class Model { }

            public class ModelCrumbs
            {
                [Crumb(Key = "draw")] public void Draw(IModel input) { }
                [Crumb(Key = "rows")] public void SaveRows(List<Shop.Row> input) { }
                [Crumb(Key = "row")] public void SaveRow(Shop.Row input) { }
                [Crumb(Key = "load")] public Shop.Row[] LoadRows() => [];
                [Crumb(Key = "object")] public void Take(object input) { }
                [Crumb(Key = "model")] public void Take(IModel input) { }
            }


            """;

        return GeneratorRunner.Run(
            new GeneratorRunOptions
            {
                IncludeOrleans = false,
                OtherGeneratorSource = "namespace Shop; public partial class Model : IModel { public string Name => \"n\"; } public class Row { }",
            },
            CallerOf(call, Crumbs + Models));
    }

    private static List<string> CallsOf(string call)
    {
        var outcome = Run(call);

        outcome.Errors.ShouldBeEmpty();
        outcome.WarningsInGeneratedCrumbs.ShouldBeEmpty();
        outcome.AnalyzeAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult().ShouldBeEmpty();
        return CallsOf(outcome);
    }

    private static List<string> CallsOf(GeneratorOutcome outcome)
    {
        var flow = new RecordingFlowClient();
        var run = Assembly.Load(outcome.Emit()).GetType("Shop.Caller")!.GetMethod("Run")!;
        ((Task)run.Invoke(null, [flow])!).GetAwaiter().GetResult();
        return flow.Calls;
    }

    private static async Task ShouldFailAsync(string call, string id, string message)
    {
        var outcome = Run(call);

        await ShouldBeReportedByAnalyzerAsync(outcome, id, message);
    }

    private static async Task ShouldBeReportedByAnalyzerAsync(GeneratorOutcome outcome, string id, string message)
    {
        // neither the compiler nor a generator: an error of a generator would hide the ones of the compiler
        outcome.Errors.ShouldBeEmpty();
        var problem = (await outcome.AnalyzeAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem();

        problem.Id.ShouldBe(id);
        problem.Severity.ShouldBe(DiagnosticSeverity.Error);
        problem.GetMessage().ShouldContain(message);
    }
}
