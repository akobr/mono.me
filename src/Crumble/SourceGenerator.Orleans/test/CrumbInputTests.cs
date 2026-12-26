using Microsoft.CodeAnalysis;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>Crumbs written in the many ways C# allows: each either works or gets a clear diagnostic.</summary>
public class CrumbInputTests
{
    private const string Usings =
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using _42.Crumble;

        """;

    [Fact]
    public void A_method_with_an_unrelated_attribute_is_ignored()
    {
        ShouldCompile("""
                      namespace D;
                      public class C
                      {
                          [Crumb] public void A() { }
                          [Obsolete] public void NotACrumb() { }
                      }
                      """);
    }

    [Theory]
    [InlineData("Crumb")]
    [InlineData("CrumbAttribute")]
    [InlineData("_42.Crumble.Crumb")]
    [InlineData("global::_42.Crumble.CrumbAttribute")]
    public void The_attribute_can_be_written_in_any_form(string attribute)
    {
        var outcome = ShouldCompile($$"""
                                      namespace D;
                                      public class C { [{{attribute}}] public void A() { } }
                                      """);

        outcome.ProxyNames.ShouldHaveSingleItem();
    }

    [Fact]
    public void Trigger_attributes_can_be_written_with_the_full_name()
    {
        var outcome = ShouldCompile("""
                                    namespace D;
                                    public class C { [Crumb, TimeActionAttribute("* * * * *")] public void A(DateTime time) { } }
                                    """);

        outcome.CrumbleText("ActionRegistrations").ShouldContain("TimeActionAttribute(\"* * * * *\")");
    }

    [Fact]
    public void Crumbs_can_be_in_several_namespaces()
    {
        var outcome = ShouldCompile("""
                                    namespace Shop.Orders { public class A { [Crumb] public void X() { } } }
                                    namespace Shop.Billing { public class B { [Crumb] public void Y() { } } }
                                    """);

        outcome.ProxyNames.Count().ShouldBe(2);
        outcome.CrumbleText("CrumblesEntryPoint").ShouldMatch(@"namespace Shop\r?\n");
    }

    [Fact]
    public void Classes_of_the_same_name_can_be_in_different_namespaces()
    {
        var outcome = ShouldCompile("""
                                    namespace N1 { public class Same { [Crumb] public void X() { } } }
                                    namespace N2 { public class Same { [Crumb] public void Y() { } } }
                                    """);

        outcome.ProxyNames.Count().ShouldBe(2);
    }

    [Fact]
    public void Same_method_in_same_named_classes_of_different_namespaces_gets_two_grains()
    {
        var outcome = ShouldCompile(
            """
            namespace N1 { public class Same { [Crumb] public void X() { } } }
            """,
            """
            namespace N2 { public class Same { [Crumb] public void X() { } } }
            """);

        outcome.ProxyNames.Count().ShouldBe(2);
    }

    [Fact]
    public void A_class_in_the_global_namespace_works()
    {
        ShouldCompile("public class C { [Crumb] public void A() { } }");
    }

    [Fact]
    public void Block_namespaces_keep_their_own_using_directives()
    {
        var outcome = ShouldCompile(
            """
            namespace Models { [Orleans.GenerateSerializer] public class Thing { } }

            namespace Outer
            {
                using Models;

                namespace Inner
                {
                    using Alias = Models.Thing;

                    public class C
                    {
                        [Crumb] public Thing A(Alias input) => input;
                    }
                }
            }
            """);

        outcome.ProxyNames.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_using_alias_in_a_signature_resolves()
    {
        ShouldCompile("""
                      using Money = System.Decimal;

                      namespace D;
                      public class C { [Crumb] public Task<Money> Price(Money input) => Task.FromResult(input); }
                      """);
    }

    [Fact]
    public void A_type_nested_in_the_crumb_class_is_qualified()
    {
        var outcome = ShouldCompile("""
                                    namespace D;
                                    public class C
                                    {
                                        [Crumb] public List<Input> A(Dictionary<string, Input> input) => [];

                                        [Orleans.GenerateSerializer]
                                        public class Input { }
                                    }
                                    """);

        outcome.CrumbleText("Crumbs.D.C").ShouldContain("List<C.Input>");
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<Input>", "System.Collections.Generic.List<C.Input>")]
    [InlineData("global::System.Collections.Generic.List<Input>", "global::System.Collections.Generic.List<C.Input>")]
    [InlineData("System.Collections.Generic.Dictionary<string, List<Input>>", "System.Collections.Generic.Dictionary<string, List<C.Input>>")]
    [InlineData("Generic::List<Input>", "Generic::List<C.Input>")]
    [InlineData("List<C.Input>", "List<C.Input>")]
    [InlineData("D.C.Input", "D.C.Input")]
    public void A_nested_type_is_qualified_inside_a_qualified_name(string written, string expected)
    {
        var outcome = ShouldCompile($$"""
                                      using Generic = System.Collections.Generic;

                                      namespace D;
                                      public class C
                                      {
                                          [Crumb] public void A({{written}} input) { }

                                          [Orleans.GenerateSerializer]
                                          public class Input { }
                                      }
                                      """);

        outcome.CrumbleText("Crumbs.D.C").ShouldContain($"ExecuteCrumb({expected} input)");
    }

    [Fact]
    public void A_type_nested_in_a_base_class_is_reported_with_how_to_write_it()
    {
        var outcome = GeneratorRunner.Run(Usings + """
                                                   namespace D;
                                                   public class Base
                                                   {
                                                       [Orleans.GenerateSerializer]
                                                       public class Input { }
                                                   }

                                                   public class C : Base
                                                   {
                                                       [Crumb] public void A(Input input) { }
                                                   }
                                                   """);

        outcome.GeneratorDiagnostics.ShouldContain(static diagnostic => diagnostic.Id == "CRUMB0010" && diagnostic.GetMessage().Contains("D.Base.Input"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[Orleans.GenerateSerializer] public class Input { }")] // the simple name then binds to another type
    public void A_type_nested_in_another_part_of_the_class_always_fails_with_how_to_write_it(string sameName)
    {
        var outcome = GeneratorRunner.Run(
            Usings + "namespace D; public partial class C { [Crumb] public void A(Input input) { } }",
            $"namespace D; {sameName} public partial class C {{ [Orleans.GenerateSerializer] public class Input {{ }} }}");

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0010");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.GetMessage().ShouldContain("D.C.Input");
    }

    [Fact]
    public void A_partial_class_can_have_crumbs_in_several_files()
    {
        var outcome = ShouldCompile(
            """
            using Thing = System.Int32;

            namespace D;
            public partial class C { [Crumb] public void A(Thing input) { } }
            """,
            """
            using Thing = System.String;

            namespace D;
            public partial class C { [Crumb] public void B(Thing input) { } }
            """);

        outcome.ProxyNames.Count().ShouldBe(2);
        outcome.CrumbleText("GrainKeys").ShouldContain("public const string A");
        outcome.CrumbleText("GrainKeys").ShouldContain("public const string B");
    }

    [Fact]
    public void A_record_class_can_hold_crumbs()
    {
        ShouldCompile("""
                      namespace D;
                      public record C { [Crumb] public void A() { } }
                      """);
    }

    [Theory]
    [InlineData("GrainFactory")]
    [InlineData("grainFactory")]
    [InlineData("ContextKey")]
    [InlineData("contextProvider")]
    [InlineData("ExecuteCrumb")]
    [InlineData("grain")]
    public void A_crumb_can_have_the_name_of_something_in_the_generated_code(string method)
    {
        ShouldCompile($$"""
                        namespace D;
                        public class C { [Crumb] public string {{method}}(string input) => input; }
                        """);
    }

    [Theory]
    [InlineData("namespace D; public class @class { [Crumb] public void A() { } }")]
    [InlineData("namespace D; public class @Plain { [Crumb] public void @Method() { } }")]
    [InlineData("namespace D; public class C { [Crumb] public Task<string> @await(string input) => Task.FromResult(input); }")]
    [InlineData("namespace D; public class C { [Crumb, MessageAction] public void @new(string input) { } }")]
    [InlineData("namespace @D; public class C { [Crumb] public void A(@Input input) { } [Orleans.GenerateSerializer] public class Input { } }")]
    public void Names_can_be_escaped(string source)
    {
        ShouldCompile(source).ProxyNames.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("namespace @event.@class.Plain; public class C { [Crumb] public void A() { } }")]
    [InlineData("namespace @event { namespace @class { public class C { [Crumb] public void A() { } } } }")]
    [InlineData("namespace D; public class @class { [Crumb] public void A(@struct input) { } [Orleans.GenerateSerializer] public class @struct { } }")]
    [InlineData("namespace D; public class @class { [Crumb] public void A(Input input) { } [Orleans.GenerateSerializer] public class @Input { } }")]
    public void Names_that_the_Orleans_generator_does_not_escape_are_escaped_in_the_grains(string source)
    {
        // a hand-written grain in such a namespace, or with a model nested in such a class, does not compile either
        var outcome = GeneratorRunner.Run(new GeneratorRunOptions { IncludeOrleans = false }, Usings + source);

        outcome.Errors.ShouldBeEmpty();
        outcome.GeneratorDiagnosticIds.ShouldBeEmpty();
        outcome.CrumbleSources.ShouldNotBeEmpty();
    }

    [Fact]
    public void Inactive_preprocessor_branches_follow_the_options_of_the_project()
    {
        const string Source = Usings + """
                                       namespace D;
                                       public class C
                                       {
                                       #if FEATURE
                                           [Crumb] public void A() { }
                                       #endif
                                       }
                                       """;

        GeneratorRunner.Run(Source).ProxyNames.ShouldBeEmpty();
        GeneratorRunner.Run(new GeneratorRunOptions { PreprocessorSymbols = ["FEATURE"] }, Source).ProxyNames.ShouldHaveSingleItem();
    }

    [Fact]
    public void Overloads_with_different_parameter_counts_get_their_own_grains()
    {
        var outcome = ShouldCompile("""
                                    namespace D;
                                    public class C
                                    {
                                        [Crumb] public void A() { }
                                        [Crumb] public void A(int input) { }
                                    }
                                    """);

        outcome.ProxyNames.Count().ShouldBe(2);
    }

    [Fact]
    public void Overloads_with_the_same_parameter_count_need_their_own_keys()
    {
        var outcome = GeneratorRunner.Run(Usings + """
                                                   namespace D;
                                                   public class C
                                                   {
                                                       [Crumb] public void A(int input) { }
                                                       [Crumb] public void A(string input) { }
                                                   }
                                                   """);

        outcome.GeneratorDiagnosticIds.ShouldContain("CRUMB0005");
        outcome.CrumbleException.ShouldBeNull();
    }

    [Fact]
    public void Overloads_with_explicit_keys_work()
    {
        var outcome = ShouldCompile("""
                                    namespace D;
                                    public class C
                                    {
                                        [Crumb(Key = "ints")] public void A(int input) { }
                                        [Crumb(Key = "strings")] public void A(string input) { }
                                    }
                                    """);

        outcome.ProxyNames.Count().ShouldBe(2);
    }

    [Theory]
    [InlineData("[Other.Crumb(Key = \"other\")]", "CRUMB0002")] // read as a crumb, but it is not the Crumble attribute
    [InlineData("[Job(Key = \"other\")]", "CRUMB0001")] // the Crumble attribute, but the reader cannot see it
    public void An_overload_does_not_hide_a_problem_of_another_overload(string attribute, string expectedId)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     using Job = _42.Crumble.CrumbAttribute;

                                                     namespace Other { public class CrumbAttribute : Attribute { public string? Key { get; set; } } }

                                                     namespace D
                                                     {
                                                         public class C
                                                         {
                                                             [Crumb(Key = "real")] public void Run(string input) { }
                                                             {{attribute}} public void Run(int input) { }
                                                         }
                                                     }
                                                     """);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(expectedId);
    }

    [Fact]
    public void A_key_is_written_as_a_valid_literal()
    {
        var outcome = ShouldCompile("""
                                    namespace D;
                                    public class C { [Crumb(Key = @"folder\""name")] public void A() { } }
                                    """);

        outcome.CrumbleText("GrainKeys").ShouldContain("""
                                                       "folder\\\"name"
                                                       """);
    }

    [Theory]
    [InlineData("public static void A() { }", "static")]
    [InlineData("public void A<T>() { }", "generic")]
    [InlineData("public void A(int x, string y) { }", "at most one parameter")]
    [InlineData("public void A(ref int x) { }", "modifiers")]
    [InlineData("public void A(params int[] x) { }", "modifiers")]
    public void An_unsupported_method_is_reported_and_generates_nothing(string method, string reason)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     public class C { [Crumb] {{method}} }
                                                     """);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0003");
        diagnostic.GetMessage().ShouldContain(reason);
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        outcome.CrumbleSources.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("internal class C { [Crumb] public void A() { } }", "public")]
    [InlineData("class C { [Crumb] public void A() { } }", "public")]
    [InlineData("public class C<T> { [Crumb] public void A() { } }", "generic")]
    [InlineData("public abstract class C { [Crumb] public void A() { } }", "abstract")]
    [InlineData("public class O { public class C { [Crumb] public void A() { } } }", "nested")]
    [InlineData("public struct C { [Crumb] public void A() { } }", "a class")]
    public void An_unsupported_class_is_reported_and_generates_nothing(string declaration, string reason)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     {{declaration}}
                                                     """);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0004");
        diagnostic.GetMessage().ShouldContain(reason);
        outcome.CrumbleSources.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("TimeAction(\"* * * * *\")", "")]
    [InlineData("TimeAction(\"* * * * *\")", "int input")]
    [InlineData("MessageAction", "")]
    [InlineData("MessageAction", "int input")]
    [InlineData("VolumeAction", "")]
    [InlineData("VolumeAction", "int input")]
    public void A_trigger_that_does_not_fit_the_signature_is_reported(string trigger, string parameter)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     public class C { [Crumb, {{trigger}}] public void A({{parameter}}) { } }
                                                     """);

        outcome.GeneratorDiagnosticIds.ShouldContain("CRUMB0006");
    }

    [Theory]
    [InlineData("""[Crumb, TimeAction("* * * * *")] public void A(DateTime input) { }""")]
    [InlineData("[Crumb, MessageAction] public void A(string input) { }")]
    [InlineData("[Crumb, MessageAction] public void A(MessageModel input) { }")]
    [InlineData("[Crumb, VolumeAction] public void A(string input) { }")]
    public void A_trigger_that_fits_the_signature_compiles(string method)
    {
        var outcome = ShouldCompile($$"""
                                      namespace D;
                                      public class C { {{method}} }
                                      """);

        outcome.CrumbleText("ActionRegistrations").ShouldContain("RegisterAction");
    }

    /// <summary>The triggers of time and volumes must not wait for their crumbs, while a message is deleted only after its crumb.</summary>
    [Theory]
    [InlineData("""[Crumb(Key = "crumb"), TimeAction("* * * * *")] public void A(DateTime input) { }""", "IFlowClient", "StartCrumbAsync(\"crumb\", input)")]
    [InlineData("[Crumb, MessageAction] public void A(MessageModel input) { }", "ICExecutor", "A(input)")]
    [InlineData("[Crumb, MessageAction] public void A(string input) { }", "ICExecutor", "A(input.MessageText)")]
    [InlineData("""[Crumb(Key = "crumb"), VolumeAction] public void A(string input) { }""", "IFlowClient", "StartCrumbAsync(\"crumb\", input)")]
    public void Only_a_message_trigger_waits_for_its_crumb(string crumb, string service, string call)
    {
        var outcome = ShouldCompile($$"""
                                      namespace D;
                                      public class C { {{crumb}} }
                                      """);

        var registrations = outcome.CrumbleText("ActionRegistrations");
        registrations.ShouldContain($".{service}>(services);");
        registrations.ShouldContain($"return service.{call};");
    }

    /// <summary>A volume trigger starts such a crumb for changed entities too.</summary>
    [Theory]
    [InlineData("[Crumb]", false)]
    [InlineData("[Crumb(IsSingleAndSynchronized = false)]", false)]
    [InlineData("[Crumb(IsSingleAndSynchronized = true)]", true)]
    public void A_trigger_knows_whether_its_crumb_is_synchronised(string crumb, bool expected)
    {
        var outcome = ShouldCompile($$"""
                                      namespace D;
                                      public class C { {{crumb}} [VolumeAction] public void A(string input) { } }
                                      """);

        outcome.CrumbleText("ActionRegistrations").Contains("IsSingleAndSynchronized = true,").ShouldBe(expected);
    }

    [Theory]
    [InlineData("Text")]
    [InlineData("string?")]
    [InlineData("Sys.String")]
    public void A_message_trigger_passes_the_text_to_a_string_in_any_form(string type)
    {
        var outcome = ShouldCompile($$"""
                                      using Text = System.String;
                                      using Sys = System;

                                      namespace D;
                                      public class C { [Crumb, MessageAction] public void A({{type}} input) { } }
                                      """);

        outcome.CrumbleText("ActionRegistrations").ShouldContain("service.A(input.MessageText)");
    }

    [Theory]
    [InlineData("ResultTask", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("Tasks.Task<int>", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("Tasks.ValueTask<int>", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("Tasks::Task<int>", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("System.Threading.Tasks.Task<int>", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("global::System.Threading.Tasks.Task<int>", "global::System.Threading.Tasks.Task<int> A()")]
    [InlineData("PlainTask", "global::System.Threading.Tasks.Task A()")]
    [InlineData("Work.Task", "global::System.Threading.Tasks.Task<Work.Task> A()")] // a type of the user, not awaitable
    [InlineData("Work.Task<int>", "global::System.Threading.Tasks.Task<Work.Task<int>> A()")]
    [InlineData("WorkTask", "global::System.Threading.Tasks.Task<WorkTask> A()")]
    public void A_task_is_told_apart_from_other_types(string type, string expected)
    {
        var outcome = ShouldCompile($$"""
                                      using Tasks = System.Threading.Tasks;
                                      using ResultTask = System.Threading.Tasks.Task<int>;
                                      using PlainTask = System.Threading.Tasks.Task;
                                      using WorkTask = Work.Task;

                                      namespace Work
                                      {
                                          [Orleans.GenerateSerializer] public class Task { }
                                          [Orleans.GenerateSerializer] public class Task<T> { }
                                      }

                                      namespace D
                                      {
                                          public class C { [Crumb] public {{type}} A() => default!; }
                                      }
                                      """);

        outcome.CrumbleText("Crumbs.D.C").ShouldContain(expected);
    }

    [Theory]
    [InlineData("using Task = Task;")]
    [InlineData("using Task = Other; using Other = Task;")]
    public void An_alias_of_itself_does_not_stop_the_generator(string usings)
    {
        // code like this does not compile, but an editor runs the generator on it while it is written
        var outcome = GeneratorRunner.Run(usings + " public class C { [_42.Crumble.Crumb] public Task A() => default!; }");

        outcome.CrumbleException.ShouldBeNull();
        outcome.CrumbleText("GrainKeys").ShouldContain("C.A.");
    }

    [Theory]
    [InlineData("[Crumb] public Shared A() => default!;", "", "global::System.Threading.Tasks.Task<int>")]
    [InlineData("[Crumb, MessageAction] public void A(SharedText input) { }", "", "string")]
    [InlineData("[Crumb] public Task A() => default!;", "[Orleans.GenerateSerializer] public class Task { }", "global::D.Task")]
    [InlineData("[Crumb] public Task<int> A() => default!;", "[Orleans.GenerateSerializer] public class Task<T> { }", "global::D.Task<int>")]
    public void A_type_the_reader_would_take_for_another_is_reported_with_how_to_write_it(string method, string type, string expected)
    {
        var outcome = GeneratorRunner.Run(
            Usings + $$"""
                       namespace D;
                       {{type}}
                       public class C { {{method}} }
                       """,
            """
            global using Shared = System.Threading.Tasks.Task<int>;
            global using SharedText = System.String;
            """);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0011");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.GetMessage().ShouldContain($"'{expected}'");
    }

    [Theory]
    [InlineData("""[Crumb(Key = D.Keys.Value)] public void A() { }""")]
    [InlineData("""[Crumb, TimeAction(D.Keys.Value)] public void A(DateTime input) { }""")]
    [InlineData("""[Crumb, VolumeAction(PathFilter = D.Keys.Value)] public void A(string input) { }""")]
    public void A_non_literal_attribute_argument_is_reported(string method)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     public static class Keys { public const string Value = "x"; }
                                                     public class C { {{method}} }
                                                     """);

        outcome.GeneratorDiagnosticIds.ShouldContain("CRUMB0008");
    }

    [Fact]
    public void An_attribute_alias_is_not_discovered_and_says_so()
    {
        var outcome = GeneratorRunner.Run(Usings + """
                                                   using Job = _42.Crumble.CrumbAttribute;

                                                   namespace D;
                                                   public class C { [Job] public void A() { } }
                                                   """);

        outcome.GeneratorDiagnosticIds.ShouldBe(["CRUMB0001"]);
    }

    [Fact]
    public void Another_attribute_named_crumb_is_reported()
    {
        var outcome = GeneratorRunner.Run("""
                                          using System;

                                          namespace D;
                                          public class CrumbAttribute : Attribute { }
                                          public class C { [Crumb] public void A() { } }
                                          """);

        outcome.GeneratorDiagnosticIds.ShouldBe(["CRUMB0002"]);
    }

    [Theory]
    [InlineData("public void A(Plain input) { }")]
    [InlineData("public Plain A() => new();")]
    [InlineData("public Task<Plain> A() => Task.FromResult(new Plain());")]
    [InlineData("public void A(List<Plain> input) { }")]
    [InlineData("public void A(Plain[] input) { }")]
    public void A_type_without_a_serializer_gets_a_warning(string method)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     public class Plain { }
                                                     public class C { [Crumb] {{method}} }
                                                     """);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0007");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        outcome.Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("public void A(int input) { }")]
    [InlineData("public string A(List<Guid> input) => string.Empty;")]
    [InlineData("public Dictionary<string, DateTime> A() => [];")]
    [InlineData("public void A(Serializable input) { }")]
    [InlineData("public void A(List<Serializable> input) { }")]
    [InlineData("public void A(Status input) { }")]
    [InlineData("public Task<Status?> A(List<Status> input) => Task.FromResult<Status?>(null);")]
    public void A_type_with_a_serializer_gets_no_warning(string method)
    {
        var outcome = GeneratorRunner.Run(Usings + $$"""
                                                     namespace D;
                                                     [Orleans.GenerateSerializer] public class Serializable { }
                                                     public enum Status { Open }
                                                     public class C { [Crumb] {{method}} }
                                                     """);

        outcome.GeneratorDiagnostics.ShouldBeEmpty();
        outcome.Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Task", "global using Task = System.Threading.Tasks.Task<int>;", "global::System.Threading.Tasks.Task<int>")]
    [InlineData("ValueTask", "global using ValueTask = System.Threading.Tasks.ValueTask<int>;", "global::System.Threading.Tasks.ValueTask<int>")]
    public void A_result_hidden_by_an_alias_of_another_file_is_reported(string type, string alias, string expected)
    {
        var outcome = GeneratorRunner.Run(
            $"namespace D; public class C {{ [_42.Crumble.Crumb] public {type} A() => default!; }}",
            alias);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0011");
        diagnostic.GetMessage().ShouldContain($"'{expected}'");
    }

    [Theory]
    [InlineData("public class Order { [Crumb] public void ItemAdd() { } }", "public class OrderItem { [Crumb] public void Add() { } }", "D.Order.ItemAdd()", "D.OrderItem.Add()")]
    [InlineData("public partial class C { [Crumb] public void Run() { } }", "public partial class C { [Crumb] public void Run(string input) { } }", "D.C.Run()", "D.C.Run(string)")]
    public void Crumbs_that_would_share_a_grain_name_are_reported(string first, string second, string firstCrumb, string secondCrumb)
    {
        var outcome = GeneratorRunner.Run(Usings + "namespace D; " + first, Usings + "namespace D; " + second);

        var diagnostic = outcome.GeneratorDiagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("CRUMB0012");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.GetMessage().ShouldContain($"'{firstCrumb}'");
        diagnostic.GetMessage().ShouldContain($"'{secondCrumb}'");
    }

    private static GeneratorOutcome ShouldCompile(params string[] sources)
    {
        var outcome = GeneratorRunner.Run(sources.Select(static source => Usings + source).ToArray());

        outcome.CrumbleException.ShouldBeNull();
        outcome.Errors.ShouldBeEmpty();
        outcome.GeneratorDiagnosticIds.ShouldBeEmpty();
        return outcome;
    }
}
