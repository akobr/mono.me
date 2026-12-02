using System.IO.Abstractions;
using System.Text.Json;

using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.UnitTests.Support;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The catalog against the data set "exhibit", whose files are linked into the output of the tests. The Director
// remembers nothing: what it puts back is what the catalog says. So every restore value must be the value that the
// seed of the stage wrote, and every write must hit something that the set holds.
public class CatalogAgainstDataTests
{
    private const string BaselineName = "_baseline";

    private static readonly IFileSystem Files = new FileSystem();
    private static readonly string DataSet = Files.Path.Combine(AppContext.BaseDirectory, "exhibit");

    // name -> write: "kaboom/prefix" for a step, "_baseline/0" for a write of the baseline
    private static readonly Dictionary<string, ScenarioWrite> AllWrites = ReadWrites();

    public static TheoryData<string> Writes()
    {
        return new TheoryData<string>(AllWrites.Keys);
    }

    public static TheoryData<string> Restores()
    {
        return new TheoryData<string>(AllWrites.Where(write => write.Value.Restore is not null).Select(write => write.Key));
    }

    public static TheoryData<string> Scenarios()
    {
        return new TheoryData<string>(TestCatalog.Embedded.Scenarios.Select(scenario => scenario.Id));
    }

    [Fact]
    public void TheDataSet_IsLinkedIntoTheOutput()
    {
        Files.Directory.Exists(DataSet).ShouldBeTrue(DataSet);
        Files.Directory.GetFiles(Files.Path.Combine(DataSet, "annotations"), "*.json").Length.ShouldBe(30);
        Files.Directory.GetFiles(Files.Path.Combine(DataSet, "configurations"), "*.conf.json").Length.ShouldBe(30);
        ReadPairs().Count.ShouldBe(20);

        // every scenario of the catalog and the baseline are looked at
        AllWrites.Count.ShouldBe(TestCatalog.Embedded.Scenarios.Sum(scenario => scenario.Steps.Count) + TestCatalog.Embedded.Baseline.Count);
    }

    // The target exists, and a patch replaces only what its document has: a replace of a missing path is a 400.
    [Theory]
    [MemberData(nameof(Writes))]
    public void AWrite_HitsWhatTheSetHolds(string name)
    {
        var write = AllWrites[name];
        var bodies = write.Restore is { } restore ? new[] { write.Apply, restore } : [write.Apply];

        switch (write.Kind)
        {
            case WriteKind.ConfigurationPatch:
            {
                ReadAnnotation(write.Key);
                var stored = ReadConfiguration(write.Key);

                foreach (var operation in bodies.SelectMany(body => body.EnumerateArray()))
                {
                    var path = operation.GetProperty("path").GetString()!;
                    TryFind(stored, path, out _).ShouldBeTrue($"the own document of {write.Key} has no {path}");
                }

                break;
            }

            case WriteKind.AnnotationPatch:
            {
                var stored = ReadAnnotation(write.Key);

                foreach (var value in bodies.Where(body => body.TryGetProperty("Values", out _)).SelectMany(body => body.GetProperty("Values").EnumerateObject()))
                {
                    stored.GetProperty("Values").TryGetProperty(value.Name, out _).ShouldBeTrue($"the annotation {write.Key} has no value {value.Name}");
                }

                break;
            }

            default:
            {
                // a pair of the set, public (the machine of the Director has no right to a secret), and written with
                // the content type that the set gave it: another one would be a change of its own
                var pairs = ReadPairs();
                pairs.ShouldContainKey(write.Key);

                var stored = pairs[write.Key];
                stored.GetProperty("Protection").GetString().ShouldBe("Public");

                foreach (var body in bodies)
                {
                    body.GetProperty("ContentType").GetString().ShouldBe(stored.GetProperty("ContentType").GetString());
                }

                break;
            }
        }
    }

    // The restore is the value of the set: a number by its value and its kind (0 is not 0.0), and an annotation
    // without IsDisabled is one that is not disabled.
    [Theory]
    [MemberData(nameof(Restores))]
    public void ARestore_IsTheValueOfTheSet(string name)
    {
        var write = AllWrites[name];
        var restore = write.Restore!.Value;

        switch (write.Kind)
        {
            case WriteKind.ConfigurationPatch:
            {
                var stored = ReadConfiguration(write.Key);

                foreach (var operation in restore.EnumerateArray())
                {
                    var path = operation.GetProperty("path").GetString()!;
                    TryFind(stored, path, out var value).ShouldBeTrue(path);
                    ShouldBeSame(operation.GetProperty("value"), value, $"{write.Key} {path}");
                }

                break;
            }

            case WriteKind.AnnotationPatch:
            {
                var stored = ReadAnnotation(write.Key);

                foreach (var member in restore.EnumerateObject())
                {
                    switch (member.Name)
                    {
                        case "Values":
                        {
                            foreach (var value in member.Value.EnumerateObject())
                            {
                                ShouldBeSame(value.Value, stored.GetProperty("Values").GetProperty(value.Name), $"{write.Key} Values.{value.Name}");
                            }

                            break;
                        }

                        case "IsDisabled":
                        {
                            var disabled = stored.TryGetProperty("IsDisabled", out var flag) && flag.ValueKind == JsonValueKind.True;
                            member.Value.GetBoolean().ShouldBe(disabled, $"{write.Key} IsDisabled");
                            break;
                        }

                        default:
                        {
                            var expiry = stored.TryGetProperty(member.Name, out var date) ? date.GetString() : null;
                            member.Value.GetString().ShouldBe(expiry, $"{write.Key} {member.Name}");
                            break;
                        }
                    }
                }

                break;
            }

            default:
            {
                var stored = ReadPairs()[write.Key];
                restore.GetProperty("Value").GetString().ShouldBe(stored.GetProperty("Value").GetString());
                restore.GetProperty("ContentType").GetString().ShouldBe(stored.GetProperty("ContentType").GetString());
                break;
            }
        }
    }

    // A scenario that applies what is there already shows nothing.
    [Theory]
    [MemberData(nameof(Restores))]
    public void AnApply_ChangesTheValue(string name)
    {
        var write = AllWrites[name];

        write.Apply.GetRawText().ShouldNotBe(write.Restore!.Value.GetRawText());
        JsonElement.DeepEquals(write.Apply, write.Restore.Value).ShouldBeFalse();
    }

    // A Refused step must be refused by the set itself: the value breaks the schema of the annotation.
    [Fact]
    public void TheValueOfARefusedStep_BreaksTheSchemaOfTheSet()
    {
        var refused = TestCatalog.Embedded.Scenarios.SelectMany(scenario => scenario.Steps).Where(step => step.Outcome == StepOutcome.Refused).ToList();
        refused.ShouldNotBeEmpty();

        foreach (var step in refused)
        {
            step.Write.Kind.ShouldBe(WriteKind.ConfigurationPatch);
            var schema = Read(Files.Path.Combine("schemas", $"{step.Write.Key}.schema.json"));

            foreach (var operation in step.Write.Apply.EnumerateArray())
            {
                // /hr/x/y is properties.hr.properties.x.properties.y of the schema
                var path = operation.GetProperty("path").GetString()!;
                var rule = string.Concat(path.Split('/').Skip(1).Select(segment => $"/properties/{segment}"));
                TryFind(schema, rule, out var constraint).ShouldBeTrue($"the schema of {step.Write.Key} says nothing about {path}");

                var value = operation.GetProperty("value").GetDecimal();
                var tooMuch = constraint.TryGetProperty("maximum", out var maximum) && value > maximum.GetDecimal();
                var tooLittle = constraint.TryGetProperty("minimum", out var minimum) && value < minimum.GetDecimal();

                (tooMuch || tooLittle).ShouldBeTrue($"the schema of {step.Write.Key} would take {value} at {path}");
            }
        }
    }

    // The baseline clears the dates that would end a scenario by themselves, and only dates that are there.
    [Fact]
    public void TheBaseline_ClearsEveryExpiryOfATenant()
    {
        var cleared = TestCatalog.Embedded.Baseline
            .Where(write => write.Kind == WriteKind.AnnotationPatch && write.Apply.TryGetProperty("ExpiresAt", out var date) && date.ValueKind == JsonValueKind.Null)
            .Select(write => write.Key)
            .ToList();

        var expiring = Files.Directory.GetFiles(Files.Path.Combine(DataSet, "annotations"), "exe.*.json")
            .Select(path => Files.Path.GetFileNameWithoutExtension(path))
            .Where(key => ReadAnnotation(key).TryGetProperty("ExpiresAt", out _))
            .ToList();

        cleared.ShouldBe(expiring, ignoreOrder: true);
        cleared.ShouldBe(["exe.acme.crm.rocket-skates", "exe.globex.social.doomsday-ux"], ignoreOrder: true);
    }

    // The tenants of an effect are AppUsages of the set and of the effect's application, and stay Active: two years
    // from now, by the set itself or by the baseline. Otherwise a scenario would end one day with nobody touching it.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public void TheTenantsOfAnEffect_AreAppUsagesOfTheSet_ThatAreActiveInTwoYears(string id)
    {
        var inTwoYears = TimeProvider.System.GetUtcNow().AddYears(2);
        var cleared = TestCatalog.Embedded.Baseline.Where(write => write.Apply.TryGetProperty("ExpiresAt", out _)).Select(write => write.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var effect in TestCatalog.Embedded.Find(id)!.Steps.SelectMany(step => step.Effects))
        {
            foreach (var key in effect.Tenants.Concat(effect.Unchanged))
            {
                // exe.{company}.{application}.{department}
                var segments = key.Split('.');
                segments.Length.ShouldBe(4, key);
                segments[0].ShouldBe("exe", key);
                segments[2].ShouldBe(effect.App, $"{key} is no tenant of {effect.App}");

                ReadAnnotation(key);
            }

            foreach (var key in effect.Tenants)
            {
                var annotation = ReadAnnotation(key);

                (annotation.TryGetProperty("IsDisabled", out var disabled) && disabled.ValueKind == JsonValueKind.True).ShouldBeFalse($"{key} is disabled in the set");

                if (annotation.TryGetProperty("ValidFrom", out var validFrom))
                {
                    validFrom.GetDateTimeOffset().ShouldBeLessThanOrEqualTo(inTwoYears, $"{key} is not valid yet in two years");
                }

                if (annotation.TryGetProperty("ExpiresAt", out var expiresAt) && !cleared.Contains(key))
                {
                    expiresAt.GetDateTimeOffset().ShouldBeGreaterThan(inTwoYears, $"{key} expires within two years, and the baseline does not clear the date");
                }
            }
        }
    }

    private static Dictionary<string, ScenarioWrite> ReadWrites()
    {
        var writes = new Dictionary<string, ScenarioWrite>(StringComparer.Ordinal);

        foreach (var scenario in TestCatalog.Embedded.Scenarios)
        {
            foreach (var step in scenario.Steps)
            {
                writes.Add($"{scenario.Id}/{step.Id}", step.Write);
            }
        }

        for (var index = 0; index < TestCatalog.Embedded.Baseline.Count; index++)
        {
            var write = TestCatalog.Embedded.Baseline[index];
            writes.Add($"{BaselineName}/{index}", new ScenarioWrite(write.Kind, write.Key, write.Apply, Restore: null));
        }

        return writes;
    }

    private static JsonElement ReadAnnotation(string key)
    {
        return Read(Files.Path.Combine("annotations", $"{key}.json"));
    }

    private static JsonElement ReadConfiguration(string key)
    {
        return Read(Files.Path.Combine("configurations", $"{key}.conf.json"));
    }

    private static Dictionary<string, JsonElement> ReadPairs()
    {
        return Read("key-values.json").GetProperty("Items").EnumerateArray().ToDictionary(item => item.GetProperty("Key").GetString()!, StringComparer.Ordinal);
    }

    private static JsonElement Read(string relativePath)
    {
        var path = Files.Path.Combine(DataSet, relativePath);
        Files.File.Exists(path).ShouldBeTrue($"the data set has no file {relativePath}");

        using var document = JsonDocument.Parse(Files.File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    // A JSON pointer (RFC 6901) in a document.
    private static bool TryFind(JsonElement document, string pointer, out JsonElement value)
    {
        value = document;

        foreach (var token in pointer.Split('/').Skip(1))
        {
            var name = token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);

            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member))
            {
                value = member;
            }
            else if (value.ValueKind == JsonValueKind.Array && int.TryParse(name, out var index) && index >= 0 && index < value.GetArrayLength())
            {
                value = value[index];
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static void ShouldBeSame(JsonElement restore, JsonElement stored, string what)
    {
        IsSame(restore, stored).ShouldBeTrue($"{what}: the catalog restores {restore.GetRawText()}, the set holds {stored.GetRawText()}");
    }

    // Equal as the platform stores it: a whole number is not a number with a fraction, even of the same value.
    private static bool IsSame(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind)
        {
            return false;
        }

        switch (left.ValueKind)
        {
            case JsonValueKind.Number:
                return IsWhole(left) == IsWhole(right) && left.GetDecimal() == right.GetDecimal();

            case JsonValueKind.String:
                return string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal);

            case JsonValueKind.Array:
                return left.GetArrayLength() == right.GetArrayLength() && left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => IsSame(pair.First, pair.Second));

            case JsonValueKind.Object:
                return left.EnumerateObject().Count() == right.EnumerateObject().Count()
                    && left.EnumerateObject().All(member => right.TryGetProperty(member.Name, out var other) && IsSame(member.Value, other));

            default:
                return true;
        }
    }

    private static bool IsWhole(JsonElement number)
    {
        return number.GetRawText().IndexOfAny(['.', 'e', 'E']) < 0;
    }
}
