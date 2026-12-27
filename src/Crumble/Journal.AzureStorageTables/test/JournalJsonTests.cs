using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>The JSON of an input or an output has all of it, or there is none.</summary>
public class JournalJsonTests
{
    private readonly JsonSerializerOptions _options = new TableJournalSettings().SerializerOptions;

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
    [InlineData("""{"a":[1,2]}""", """{"a":[2,1]}""", false)]
    [InlineData("""{"a":{"b":"x"}}""", """{"a":{"b":"y"}}""", false)]
    [InlineData("""{"a":{}}""", """{"a":[]}""", false)]
    public void Nothing_that_was_stored_can_be_missing(string stored, string read, bool isContained)
    {
        JournalJson.IsContained(JsonElement.Parse(stored), JsonElement.Parse(read)).ShouldBe(isContained);
    }

    private string Write(object value) => JsonSerializer.Serialize(value, value.GetType(), _options);

    private class Shape
    {
        public string Name { get; } = "shape";
    }

    private sealed class Circle(int radius) : Shape
    {
        public int Radius => radius;
    }

    private sealed record Drawing(Shape Shape);

    [JsonDerivedType(typeof(Dog), "dog")]
    private abstract record Animal(string Name);

    private sealed record Dog(string Name) : Animal(Name);
}
