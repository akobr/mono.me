using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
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
        Carry(new Numbers { 1, 2 }).ShouldBe([1, 2]);
        Carry(new Buffer { 1, 2 }).ShouldBe([1, 2]);
        Carry(new Counted { 1, 2 }).Count.ShouldBe(2);
    }

    /// <summary>As of Entity Framework, whose queries have members that say how to get the items.</summary>
    [Fact]
    public void The_items_of_a_query_arrive()
    {
        Carry<IEnumerable<int>>(new Query([1, 2])).ShouldBe([1, 2]);
        Carry(new[] { 1, 2, 3 }.AsQueryable().Where(static number => number > 1).AsEnumerable()).ShouldBe([2, 3]);
    }

    /// <summary>The compiler makes a class with public fields for the parameters of the method.</summary>
    [Fact]
    public void The_items_of_a_method_with_yield_return_arrive()
    {
        Carry(Count(3)).ShouldBe([0, 1, 2]);
        Carry(new Series(Count(2))).Numbers.ShouldBe([0, 1]);

        // the class for this one is inside of another class of the compiler, because it uses a variable of this method
        var factor = 2;
        Carry(CountByFactor()).ShouldBe([0, 2, 4]);

        IEnumerable<int> CountByFactor()
        {
            for (var number = 0; number < 3; number++)
            {
                yield return number * factor;
            }
        }

        static IEnumerable<int> Count(int count)
        {
            for (var number = 0; number < count; number++)
            {
                yield return number;
            }
        }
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
        Carry(Counter.StartAt(3)).Next().ShouldBe(4);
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
    public void A_collection_that_would_arrive_as_another_kind_fails()
    {
        Carry<ISet<int>>(new HashSet<int> { 2, 1 }).ShouldBeOfType<HashSet<int>>();
        Carry<ICollection<int>>(new List<int> { 2, 1 }).ShouldBe([2, 1]);
        Carry<IDictionary<string, int>>(new Dictionary<string, int> { ["a"] = 1 })["a"].ShouldBe(1);

        // nobody can add to these
        Carry<IEnumerable<int>>(new HashSet<int> { 2, 1 }).ShouldBe([2, 1]);
        Carry<IReadOnlyCollection<int>>(new SortedSet<int> { 2, 1 }).ShouldBe([1, 2]);
        Carry<IReadOnlyDictionary<string, int>>(new SortedDictionary<string, int> { ["b"] = 2, ["a"] = 1 }).Keys.ShouldBe(["a", "b"]);

        ShouldFail<ICollection<int>>(new HashSet<int> { 2, 1 }).ShouldContain("as a list");
        ShouldFail(new Article { Tags = new HashSet<string> { "news" } }).ShouldContain("as a list");
        ShouldFail<ISet<int>>(new SortedSet<int> { 2, 1 }).ShouldContain("does not sort");
        ShouldFail<IDictionary<string, int>>(new SortedDictionary<string, int>()).ShouldContain("does not sort");
        ShouldFail<IDictionary<string, int>>(new SortedList<string, int>()).ShouldContain("does not sort");
        ShouldFail<IDictionary>(new SortedDictionary<string, int>()).ShouldContain("does not sort");
        ShouldFail<IDictionary>(new SortedList { ["b"] = 2, ["a"] = 1 }).ShouldContain("does not sort");
        ShouldFail<IImmutableSet<string>>(ImmutableSortedSet.Create("b", "a")).ShouldContain("does not sort");
        ShouldFail<IImmutableDictionary<string, int>>(ImmutableSortedDictionary<string, int>.Empty.Add("a", 1)).ShouldContain("does not sort");
    }

    [Fact]
    public void The_keys_of_a_dictionary_without_their_type_are_texts_or_fail()
    {
        Carry<IDictionary>(new Dictionary<string, int> { ["a"] = 1 })["a"].ShouldBe(1);
        Carry(new Hashtable { ["a"] = "b" })["a"].ShouldBe("b");
        Carry(new Dictionary<int, string> { [1] = "a" })[1].ShouldBe("a");

        ShouldFail<IDictionary>(new Dictionary<int, string> { [1] = "a" }).ShouldContain("System.Int32");
        ShouldFail(new Hashtable { [1] = "a" }).ShouldContain("System.Int32");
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
        ShouldFail(new Team { Name = "blue" }).ShouldContain(nameof(Team));
        ShouldFail(new ClosedTeam("blue")).ShouldContain(nameof(ClosedTeam));
        ShouldFail(new ReadOnlyTeam("blue")).ShouldContain(nameof(ReadOnlyTeam));
        ShouldFail<ICollection<int>>(new MottoTeam("blue")).ShouldContain(nameof(MottoTeam));
        ShouldFail(new Truck { Capacity = 3 }).ShouldContain(nameof(Truck));
        ShouldFail<IEnumerable<int>>(new Page(50)).ShouldContain(nameof(Page));
        ShouldFail<IEnumerable<int>>(new Chart("x")).ShouldContain(nameof(Chart));
        ShouldFail(new Lockable { IsReadOnly = true }).ShouldContain(nameof(Lockable));
        ShouldFail<IReadOnlyList<int>>(new Movements("bolt")).ShouldContain(nameof(Movements));
        ShouldFail(new QueryList { Total = 50 }).ShouldContain(nameof(QueryList));
        ShouldFail(new NamedNumbers()).ShouldContain(nameof(NamedNumbers));
        ShouldFail(new Basket(new Order("A-1", 4), new OrderList { Customer = "a" }));
        ShouldFail(new Basket(new UrgentOrder("A-1", 4, "late"), [])).ShouldContain(nameof(UrgentOrder));
        ShouldFail(new Basket(new Order("A-1", 4), [new UrgentOrder("A-1", 4, "late")]));
        ShouldFail(new Action(static () => { }));
        ShouldFail<Stream>(new MemoryStream());
        ShouldFail(typeof(Order));
        ShouldFail(new StringBuilder("text")).ShouldContain(nameof(StringBuilder));
        ShouldFail(new Note { Text = new StringBuilder("text") }).ShouldContain(nameof(StringBuilder));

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

    /// <summary>The documents say what the option costs.</summary>
    [Fact]
    public void With_references_a_circle_arrives_but_a_constructor_takes_no_list()
    {
        _settings.SerializerOptions.ReferenceHandler = ReferenceHandler.Preserve;
        var node = new Node();
        node.Next = node;

        var copy = (Node)new CrumbValues(_settings.SerializerOptions).Write(node, typeof(Node), "input of the crumb 'a'").Copy;

        copy.ShouldNotBeSameAs(node);
        copy.Next.ShouldBeSameAs(copy);
        ShouldFail(new Basket(new Order("A-1", 4), []));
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
