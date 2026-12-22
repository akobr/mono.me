using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>
/// How a context's flags and properties are written to, and read from, Orleans' request context, which carries them
/// with each grain call.
/// </summary>
public class RequestContextTransportTests
{
    private const string Flag = OrleansCrumbExecutionContext.FlagPrefix;
    private const string Property = OrleansCrumbExecutionContext.PropertyPrefix;

    public RequestContextTransportTests()
    {
        RequestContext.Clear();
    }

    [Fact]
    public void Writing_a_context_adds_its_flags_and_properties()
    {
        var tenant = new object();
        var context = Context(["a", "b"], new() { ["tenant"] = tenant, ["count"] = 3 });

        OrleansCrumbExecutionContext.WriteToRequestContext(context);

        Entries().ShouldBe(
            new Dictionary<string, object>
            {
                [Flag + "a"] = true,
                [Flag + "b"] = true,
                [Property + "tenant"] = tenant,
                [Property + "count"] = 3,
            },
            ignoreOrder: true);
        RequestContext.Get(Property + "tenant").ShouldBeSameAs(tenant);
    }

    [Fact]
    public void Writing_a_context_removes_what_it_no_longer_has_and_keeps_other_entries()
    {
        RequestContext.Set(Flag + "kept", true);
        RequestContext.Set(Flag + "removed", true);
        RequestContext.Set(Property + "removed", "value");
        RequestContext.Set("other", 5);

        OrleansCrumbExecutionContext.WriteToRequestContext(Context(["kept"], []));

        Entries().ShouldBe(new Dictionary<string, object> { [Flag + "kept"] = true, ["other"] = 5 }, ignoreOrder: true);
    }

    [Fact]
    public void Writing_a_context_replaces_a_property_that_has_another_value()
    {
        RequestContext.Set(Property + "tenant", "old");

        OrleansCrumbExecutionContext.WriteToRequestContext(Context([], new() { ["tenant"] = "new" }));

        RequestContext.Get(Property + "tenant").ShouldBe("new");
    }

    [Fact]
    public void Writing_a_context_that_matches_leaves_the_request_context_as_it_is()
    {
        var context = Context(["a"], new() { ["tenant"] = "b" });
        OrleansCrumbExecutionContext.WriteToRequestContext(context);
        var written = RequestContext.Entries;

        OrleansCrumbExecutionContext.WriteToRequestContext(context);

        // Orleans copies its entries on each write and gives out the current ones, so the same instance means no write.
        RequestContext.Entries.ShouldBeSameAs(written);
    }

    [Fact]
    public void Reading_takes_the_flags_and_properties_and_ignores_other_entries()
    {
        RequestContext.Set(Flag + "a", true);
        RequestContext.Set(Property + "tenant", "b");
        RequestContext.Set("#Crumble.Other.c", true);
        RequestContext.Set("other", 5);

        var context = OrleansCrumbExecutionContext.FromRequestContext();

        context.ContextKey.ShouldBe("default");
        context.Flags.ShouldBe(["a"]);
        context.Properties.ShouldBe(new Dictionary<string, object> { ["tenant"] = "b" });
    }

    [Fact]
    public void A_flag_and_a_property_with_an_empty_name_travel_like_any_other()
    {
        OrleansCrumbExecutionContext.WriteToRequestContext(Context([string.Empty], new() { [string.Empty] = "value" }));

        var context = OrleansCrumbExecutionContext.FromRequestContext();

        context.Flags.ShouldBe([string.Empty]);
        context.Properties.ShouldBe(new Dictionary<string, object> { [string.Empty] = "value" });
    }

    private static CrumbExecutionContext Context(string[] flags, Dictionary<string, object> properties)
    {
        return new CrumbExecutionContext
        {
            Flags = new HashSet<string>(flags, StringComparer.Ordinal),
            Properties = properties,
        };
    }

    private static Dictionary<string, object> Entries()
    {
        return RequestContext.Entries.ToDictionary(entry => entry.Key, entry => entry.Value);
    }
}
