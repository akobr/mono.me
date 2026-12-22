using _42.Crumble.SourceGenerator.Discovery;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>
/// The key of a crumb is its public name: callers of another assembly are compiled with it, so it must never change for
/// the same declaration. The expected keys are written out for that reason.
/// </summary>
public class CrumbKeyTests
{
    [Theory]
    [InlineData("Ping", 0, "OrderCrumbs.Ping.f77b80d9")]
    [InlineData("Save", 1, "OrderCrumbs.Save.9b621355")]
    public void The_default_key_of_a_crumb_stays_the_same(string method, int parameterCount, string expected)
    {
        CrumbKeyCalculator.Calculate("Shop.OrderCrumbs", "OrderCrumbs", method, genericArity: 0, parameterCount).ShouldBe(expected);
    }

    [Fact]
    public void The_generator_writes_the_default_keys_and_the_explicit_ones()
    {
        var keys = KeysOf(
            """
            using _42.Crumble;

            namespace Shop;

            public class OrderCrumbs
            {
                [Crumb] public void Ping() { }
                [Crumb] public string Save(string input) => input;
                [Crumb(Key = "explicit")] public void Explicit() { }
            }
            """);

        keys.ShouldContain("\"OrderCrumbs.Ping.f77b80d9\"");
        keys.ShouldContain("\"OrderCrumbs.Save.9b621355\"");
        keys.ShouldContain("\"explicit\"");
    }

    [Fact]
    public void Escaped_names_have_the_key_of_the_names_without_the_escape()
    {
        KeysOf(
            """
            using _42.Crumble;

            namespace Shop.@event;

            public class @OrderCrumbs { [Crumb] public void @new() { } }
            """).ShouldContain("\"OrderCrumbs.new.5112b801\"");
    }

    [Fact]
    public void The_key_does_not_depend_on_how_the_parameter_type_is_written()
    {
        static string KeyOf(string type)
        {
            return KeysOf($$"""
                            using _42.Crumble;

                            namespace D;
                            public class C { [Crumb] public void A({{type}} input) { } }
                            """);
        }

        KeyOf("string").ShouldBe(KeyOf("System.String"));
    }

    private static string KeysOf(string source)
    {
        var outcome = GeneratorRunner.Run(new GeneratorRunOptions { IncludeOrleans = false }, source);

        outcome.Errors.ShouldBeEmpty();
        return outcome.CrumbleText("GrainKeys");
    }
}
