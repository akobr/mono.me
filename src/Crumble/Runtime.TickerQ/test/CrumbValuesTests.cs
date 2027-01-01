using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>An input or an output arrives as what it was, or the call fails.</summary>
public partial class CrumbValuesTests
{
    private readonly TickerQCrumbSettings _settings = new();

    [Fact]
    public void A_value_arrives_as_a_copy()
    {
        var order = new Order("A-1", 4);

        var copy = Carry(order);

        copy.ShouldBe(order);
        copy.ShouldNotBeSameAs(order);
    }

    [Fact]
    public void Simple_values_arrive_with_their_type()
    {
        Carry("text").ShouldBe("text");
        Carry(5).ShouldBe(5);
        Carry<int?>(5).ShouldBe(5);
        Carry(1.10m).ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe("1.10");
        Carry(double.NaN).ShouldBe(double.NaN);
        Carry(DayOfWeek.Friday).ShouldBe(DayOfWeek.Friday);
        Carry(new DateTime(2027, 1, 4, 5, 0, 0, DateTimeKind.Utc)).Kind.ShouldBe(DateTimeKind.Utc);
        Carry(new DateTime(2027, 1, 4, 5, 0, 0, DateTimeKind.Unspecified)).Kind.ShouldBe(DateTimeKind.Unspecified);
        Carry(TimeSpan.FromTicks(7)).ShouldBe(TimeSpan.FromTicks(7));
        Carry(new byte[] { 1, 2 }).ShouldBe([1, 2]);
    }

    [Fact]
    public void Tuples_fields_and_collections_arrive()
    {
        Carry((Number: "A-1", Quantity: 4)).ShouldBe(("A-1", 4));
        Carry(new Point { X = 1, Y = 2 }).ShouldBe(new Point { X = 1, Y = 2 });
        Carry(new Dictionary<string, Order> { ["Key"] = new("A-1", 4) })["Key"].ShouldBe(new Order("A-1", 4));
        Carry<IReadOnlyList<Order>>([new Order("A-1", 4), new Order("A-2", 5)]).ShouldBe([new Order("A-1", 4), new Order("A-2", 5)]);
        Carry<IEnumerable<int>>(Enumerable.Range(0, 3)).ShouldBe([0, 1, 2]);
        Carry(new PlainOrderList { new("A-1", 4) }).ShouldBe([new Order("A-1", 4)]);
    }

    [Fact]
    public void An_object_arrives_as_the_type_that_it_has()
    {
        Carry<Order>(new UrgentOrder("A-1", 4, "late")).ShouldBe(new UrgentOrder("A-1", 4, "late"));
        Carry<INamed>(new Named { Name = "a", Number = 3 }).ShouldBeOfType<Named>().Number.ShouldBe(3);
        Carry<object>(new Order("A-1", 4)).ShouldBe(new Order("A-1", 4));
    }

    [Fact]
    public void Members_that_Orleans_carries_arrive_also_when_JSON_leaves_them_out()
    {
        var account = new Account("secret") { Hidden = "hidden", LeftOut = "left out", Level = 0, Roles = { "admin", "user" } };
        account.Visit("changed");

        var copy = Carry(account);

        copy.Describe().ShouldBe("secret 1 hidden 0 changed admin+user");
        copy.LeftOut.ShouldBeNull(); // as on Orleans, because it has no [Id]
    }

    [Fact]
    public void A_collection_that_compares_in_another_way_fails()
    {
        Carry(new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 1 })["a"].ShouldBe(1);
        Carry(new SortedSet<string> { "b", "a" }).ShouldBe(["a", "b"]);
        Carry(ImmutableHashSet.Create(1, 2)).ShouldBe([1, 2], ignoreOrder: true);

        ShouldFail(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        ShouldFail<IReadOnlySet<string>>(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        ShouldFail(new List<SortedSet<string>> { new(StringComparer.Ordinal) });
        ShouldFail(ImmutableDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_simple_value_that_is_declared_as_an_object_keeps_its_type()
    {
        Carry(new Anything(5L)).Value.ShouldBe(5L);
        Carry(new Anything("text")).Value.ShouldBe("text");
        Carry(new Anything(null)).Value.ShouldBeNull();
        Carry(new Dictionary<string, object> { ["day"] = new DateOnly(2027, 1, 4) })["day"].ShouldBe(new DateOnly(2027, 1, 4));
    }

    [Fact]
    public void What_would_not_arrive_as_it_is_fails()
    {
        ShouldFail(Closed.Of(5));
        ShouldFail(new Doubled { Value = 2 });
        ShouldFail(new Anything(new Order("A-1", 4))).ShouldContain(nameof(Order));
        ShouldFail(new OrderList { Customer = "a" }).ShouldContain(nameof(OrderList));
        ShouldFail<IEnumerable<Order>>(new OrderList { Customer = "a" });
        ShouldFail(new Basket(new Order("A-1", 4), new OrderList { Customer = "a" }));
        ShouldFail(new Basket(new UrgentOrder("A-1", 4, "late"), [])).ShouldContain(nameof(UrgentOrder));
        ShouldFail(new Basket(new Order("A-1", 4), [new UrgentOrder("A-1", 4, "late")]));
        ShouldFail(new Action(static () => { }));
        ShouldFail<Stream>(new MemoryStream());
        ShouldFail(typeof(Order));

        var node = new Node();
        node.Next = node;
        ShouldFail(node);
    }

    [Fact]
    public void The_failure_says_what_cannot_be_carried_and_where_to_add_a_converter()
    {
        ShouldFail(Closed.Of(5)).ShouldSatisfyAllConditions(
            static message => message.ShouldStartWith("The input of the crumb 'a' cannot be carried by a job of TickerQ."),
            static message => message.ShouldContain($"{nameof(TickerQCrumbSettings)}.{nameof(TickerQCrumbSettings.SerializerOptions)}"));
    }

    [Fact]
    public void A_converter_of_the_application_helps()
    {
        _settings.SerializerOptions.Converters.Add(new ClosedConverter());

        Carry(Closed.Of(5)).Value.ShouldBe(5);
    }

    private T Carry<T>([DisallowNull] T value)
    {
        var values = new CrumbValues(_settings.SerializerOptions);
        var (json, type, copy) = values.Write(value, typeof(T), "input of the crumb 'a'");

        // the job reads it from text
        var read = values.Read(JsonElement.Parse(json.GetRawText()), type);
        JsonSerializer.Serialize(copy, type, _settings.SerializerOptions).ShouldBe(JsonSerializer.Serialize(read, type, _settings.SerializerOptions));
        return (T)read!;
    }

    private string ShouldFail<T>([DisallowNull] T value)
    {
        return Should.Throw<NotSupportedException>(() => Carry(value)).Message;
    }

    private sealed class ClosedConverter : JsonConverter<Closed>
    {
        public override Closed Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Closed.Of(reader.GetInt32());

        public override void Write(Utf8JsonWriter writer, Closed value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
    }
}
