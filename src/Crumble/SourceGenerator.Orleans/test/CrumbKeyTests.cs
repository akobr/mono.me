using _42.Crumble.SourceGenerator.Discovery;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>The generator sees syntax and the runtime sees reflection, and they must compute the same key.</summary>
public class CrumbKeyTests
{
    [Theory]
    [InlineData(nameof(KeyedCrumbs.NoParameter), 0)]
    [InlineData(nameof(KeyedCrumbs.OneParameter), 1)]
    public void The_generator_and_reflection_compute_the_same_default_key(string method, int parameterCount)
    {
        var type = typeof(KeyedCrumbs);

        var generated = CrumbKeyCalculator.Calculate(type.FullName!, type.Name, method, genericArity: 0, parameterCount);

        generated.ShouldBe(type.GetMethod(method)!.GetCrumbKey());
    }

    [Fact]
    public void The_generator_writes_the_key_reflection_computes()
    {
        var type = typeof(KeyedCrumbs);

        var outcome = GeneratorRunner.Run(
            """
            using _42.Crumble;

            namespace _42.Crumble.SourceGenerator.UnitTests;

            public class KeyedCrumbs
            {
                [Crumb] public void NoParameter() { }
                [Crumb] public string OneParameter(string input) => input;
                [Crumb(Key = "explicit")] public void Explicit() { }
            }
            """);

        var keys = outcome.CrumbleText("GrainKeys");
        keys.ShouldContain(type.GetMethod(nameof(KeyedCrumbs.NoParameter))!.GetCrumbKey());
        keys.ShouldContain(type.GetMethod(nameof(KeyedCrumbs.OneParameter))!.GetCrumbKey());
        keys.ShouldContain("\"explicit\"");
    }

    [Fact]
    public void An_explicit_key_wins_on_both_sides()
    {
        typeof(KeyedCrumbs).GetMethod(nameof(KeyedCrumbs.Explicit))!.GetCrumbKey().ShouldBe("explicit");
    }

    [Fact]
    public void Escaped_names_have_the_key_reflection_computes()
    {
        var outcome = GeneratorRunner.Run(
            new GeneratorRunOptions { IncludeOrleans = false },
            """
            using _42.Crumble;

            namespace _42.Crumble.SourceGenerator.UnitTests.@event;

            public class @EscapedCrumbs { [Crumb] public void @new() { } }
            """);

        outcome.Errors.ShouldBeEmpty();
        outcome.CrumbleText("GrainKeys").ShouldContain($"\"{typeof(@event.EscapedCrumbs).GetMethod("new")!.GetCrumbKey()}\"");
    }

    [Fact]
    public void The_key_does_not_depend_on_how_the_parameter_type_is_written()
    {
        static string KeyOf(string type)
        {
            var outcome = GeneratorRunner.Run($$"""
                                                using _42.Crumble;

                                                namespace D;
                                                public class C { [Crumb] public void A({{type}} input) { } }
                                                """);

            return outcome.CrumbleText("GrainKeys");
        }

        KeyOf("string").ShouldBe(KeyOf("System.String"));
    }
}
