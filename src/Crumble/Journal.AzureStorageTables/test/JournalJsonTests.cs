using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>The JSON of an input or an output has all of it, or there is none.</summary>
public partial class JournalJsonTests
{
    private readonly JsonSerializerOptions _options = JournalJson.CreateWriteOptions(new TableJournalSettings().SerializerOptions);

    [Fact]
    public void The_fields_of_a_tuple_are_in_the_JSON()
    {
        Write(("orders", 42)).ShouldBe("""{"item1":"orders","item2":42}""");
    }

    [Fact]
    public void A_number_that_is_not_one_is_a_text()
    {
        Write(new[] { 1.5, double.NaN, double.PositiveInfinity }).ShouldBe("""[1.5,"NaN","Infinity"]""");
        JsonSerializer.Deserialize<double[]>("""["NaN"]""", _options).ShouldBe([double.NaN]);
    }

    [Fact]
    public void A_derived_item_is_refused()
    {
        var failure = Should.Throw<NotSupportedException>(() => Write(new List<Shape> { new Circle(2) }));

        failure.Message.ShouldContain(nameof(Circle));
        failure.Message.ShouldContain("JsonDerivedType");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_derived_item_is_refused_also_when_the_application_brings_its_own_resolver(bool isBeforeTheDefault)
    {
        var settings = new TableJournalSettings();

        if (isBeforeTheDefault)
        {
            settings.SerializerOptions.TypeInfoResolverChain.Insert(0, ShapesContext.Default);
        }
        else
        {
            settings.SerializerOptions.TypeInfoResolver = ShapesContext.Default;
        }

        var options = JournalJson.CreateWriteOptions(settings.SerializerOptions);

        JsonSerializer.Serialize(new List<Shape> { new() }, options).ShouldBe("""[{"name":"shape"}]""");
        Should.Throw<NotSupportedException>(() => JsonSerializer.Serialize(new List<Shape> { new Circle(2) }, options));
    }

    [Fact]
    public void A_derived_value_of_a_property_is_refused()
    {
        Should.Throw<NotSupportedException>(() => Write(new Drawing(new Circle(2))));
        Write(new Drawing(new Shape())).ShouldBe("""{"shape":{"name":"shape"}}""");
    }

    [Fact]
    public void A_derived_input_has_all_its_members()
    {
        Write(new Circle(2)).ShouldBe("""{"radius":2,"name":"shape"}""");
    }

    [Fact]
    public void A_derived_item_that_the_base_declares_is_read_as_itself()
    {
        var json = Write(new List<Animal> { new Dog("Rex") });

        json.ShouldBe("""[{"$type":"dog","name":"Rex"}]""");
        JsonSerializer.Deserialize<List<Animal>>(json, _options).ShouldBe([new Dog("Rex")]);
    }

    [Fact]
    public void What_the_serializer_cannot_write_is_refused()
    {
        var circle = new List<object>();
        circle.Add(circle);
        object deep = 1;

        for (var level = 0; level < 65; level++)
        {
            deep = new[] { deep };
        }

        object[] values =
        [
            circle,
            deep,
            new MemoryStream(),
            new Dictionary<Dog, int> { [new Dog("Rex")] = 1 },
            new Dictionary<(int, int), int> { [(1, 2)] = 3 },
        ];

        foreach (var value in values)
        {
            Should.Throw<Exception>(() => Write(value), value.GetType().ToString());
        }
    }

    [Theory]
    [InlineData("""{"a":1,"b":[1,{"c":null}]}""", """{"b":[1,{}],"a":1,"more":2}""", true)]
    [InlineData("""{"a":1.0}""", """{"a":1}""", true)]
    [InlineData("""{"a":1}""", """{}""", false)]
    [InlineData("""{"a":1}""", """{"a":null}""", false)]
    [InlineData("""{"a":[1,2]}""", """{"a":[1]}""", false)]
    [InlineData("""{"a":[1,1,2]}""", """{"a":[1,2,2]}""", false)]
    [InlineData("""["2026-12-27T10:15:00+05:00"]""", """["2026-12-27T06:15:00+01:00"]""", true)]
    [InlineData("""["2026-12-27T10:15:00+05:00"]""", """["2026-12-27T10:15:00+01:00"]""", false)]
    [InlineData("""{"a":{"b":"x"}}""", """{"a":{"b":"y"}}""", false)]
    [InlineData("""{"a":{}}""", """{"a":[]}""", false)]
    public void Nothing_that_was_stored_can_be_missing(string stored, string read, bool isComplete)
    {
        JournalJson.IsComplete(JsonElement.Parse(stored), JsonElement.Parse(read), _options).ShouldBe(isComplete);
    }

    [Fact]
    public void Only_a_set_can_have_another_order()
    {
        // as from another process, where an immutable set of texts has another order
        IsRead<SortedSet<int>>("[3,2,1]").ShouldBeTrue();
        IsRead<Dictionary<string, SortedSet<int>>>("""{"a":[1,2],"b":[3,2,1]}""").ShouldBeTrue();
        IsRead<List<int>>("[3,2,1]").ShouldBeTrue();

        // it is read upside down
        IsRead<Stack<int>>("[3,2,1]").ShouldBeFalse();
        IsRead<Dictionary<string, Stack<int>>>("""{"a":[3,2,1]}""").ShouldBeFalse();

        bool IsRead<T>(string stored)
            where T : notnull => JournalJson.IsComplete(JsonElement.Parse(stored), JsonSerializer.Deserialize<T>(stored, _options)!, _options);
    }

    [Fact]
    public void What_would_be_lost_has_a_remedy()
    {
        IsReadBack(new Closed(7)).ShouldBeFalse();
        IsReadBack(new Opened(7)).ShouldBeTrue();

        bool IsReadBack<T>(T value)
            where T : Lines
        {
            value.Items.Add("line");
            var stored = JsonSerializer.SerializeToElement(value, _options);
            return JournalJson.IsComplete(stored, stored.Deserialize<T>(_options)!, _options);
        }
    }

    [Fact]
    public void A_large_dictionary_does_not_take_long()
    {
        var value = Enumerable.Range(0, 100_000).ToDictionary(static number => $"key {number}");
        var stored = JsonSerializer.SerializeToElement(value, _options);
        var start = TimeProvider.System.GetTimestamp();

        JournalJson.IsComplete(stored, value, _options).ShouldBeTrue();

        // a search of the whole object for each member takes about 20 seconds
        TimeProvider.System.GetElapsedTime(start).ShouldBeLessThan(TimeSpan.FromSeconds(5));
    }

    private string Write(object value) => JsonSerializer.Serialize(value, value.GetType(), _options);

    internal class Shape
    {
        public string Name { get; } = "shape";
    }

    private sealed class Circle(int radius) : Shape
    {
        public int Radius => radius;
    }

    private sealed record Drawing(Shape Shape);

    private abstract class Lines
    {
        public abstract int Number { get; protected set; }

        public abstract List<string> Items { get; }
    }

    private sealed class Closed : Lines
    {
        public Closed()
        {
        }

        public Closed(int number) => Number = number;

        public override int Number { get; protected set; }

        public override List<string> Items { get; } = [];
    }

    private sealed class Opened : Lines
    {
        public Opened()
        {
        }

        public Opened(int number) => Number = number;

        [JsonInclude]
        public override int Number { get; protected set; }

        [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
        public override List<string> Items { get; } = [];

        [JsonIgnore]
        public long Now => TimeProvider.System.GetTimestamp();
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(List<Shape>))]
    private sealed partial class ShapesContext : JsonSerializerContext;

    [JsonDerivedType(typeof(Dog), "dog")]
    private abstract record Animal(string Name);

    private sealed record Dog(string Name) : Animal(Name);
}
