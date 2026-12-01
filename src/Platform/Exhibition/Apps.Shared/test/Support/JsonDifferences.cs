using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// What differs between two JSON documents, member by member: objects whatever the order of their members, arrays item
// by item in order, and numbers by value, so 99.0 is 99 (a number has one text in a file and may have another after
// a round trip through a database).
internal static class JsonDifferences
{
    // One line per difference, with the path of the member in dots and brackets; ignore gets that path.
    public static IReadOnlyList<string> Find(JToken expected, JToken actual, Func<string, bool>? ignore = null)
    {
        var differences = new List<string>();
        Compare(expected, actual, string.Empty, ignore ?? (_ => false), differences);
        return differences;
    }

    // The objects of both documents whose members are not in the same order. A merge appends a new member, so the order
    // of the members tells the order of the merged documents.
    public static IReadOnlyList<string> FindMemberOrder(JToken expected, JToken actual)
    {
        var differences = new List<string>();
        CompareOrder(expected, actual, string.Empty, differences);
        return differences;
    }

    private static void Compare(JToken expected, JToken actual, string path, Func<string, bool> ignore, List<string> differences)
    {
        if (ignore(path))
        {
            return;
        }

        switch (expected)
        {
            case JObject expectedObject when actual is JObject actualObject:
            {
                foreach (var property in expectedObject.Properties())
                {
                    var memberPath = Member(path, property.Name);
                    var actualProperty = actualObject.Property(property.Name, StringComparison.Ordinal);

                    if (actualProperty is not null)
                    {
                        Compare(property.Value, actualProperty.Value, memberPath, ignore, differences);
                    }
                    else if (!ignore(memberPath))
                    {
                        differences.Add($"{memberPath}: expected {Print(property.Value)}, but the member is missing");
                    }
                }

                foreach (var property in actualObject.Properties().Where(property => expectedObject.Property(property.Name, StringComparison.Ordinal) is null))
                {
                    var memberPath = Member(path, property.Name);

                    if (!ignore(memberPath))
                    {
                        differences.Add($"{memberPath}: not expected, but was {Print(property.Value)}");
                    }
                }

                break;
            }

            case JArray expectedArray when actual is JArray actualArray && expectedArray.Count == actualArray.Count:
            {
                for (var index = 0; index < expectedArray.Count; index++)
                {
                    Compare(expectedArray[index], actualArray[index], $"{path}[{index}]", ignore, differences);
                }

                break;
            }

            default:
            {
                if (!AreEqualValues(expected, actual))
                {
                    differences.Add($"{path}: expected {Print(expected)}, but was {Print(actual)}");
                }

                break;
            }
        }
    }

    private static void CompareOrder(JToken expected, JToken actual, string path, List<string> differences)
    {
        switch (expected)
        {
            case JObject expectedObject when actual is JObject actualObject:
            {
                var expectedNames = expectedObject.Properties().Select(property => property.Name).ToList();
                var actualNames = actualObject.Properties().Select(property => property.Name).ToList();

                if (!expectedNames.SequenceEqual(actualNames, StringComparer.Ordinal))
                {
                    differences.Add($"{(path.Length == 0 ? "(the document)" : path)}: expected the members {string.Join(", ", expectedNames)}, but they were {string.Join(", ", actualNames)}");
                }

                foreach (var property in expectedObject.Properties())
                {
                    if (actualObject.Property(property.Name, StringComparison.Ordinal) is { } actualProperty)
                    {
                        CompareOrder(property.Value, actualProperty.Value, Member(path, property.Name), differences);
                    }
                }

                break;
            }

            case JArray expectedArray when actual is JArray actualArray:
            {
                for (var index = 0; index < Math.Min(expectedArray.Count, actualArray.Count); index++)
                {
                    CompareOrder(expectedArray[index], actualArray[index], $"{path}[{index}]", differences);
                }

                break;
            }
        }
    }

    private static bool AreEqualValues(JToken expected, JToken actual)
    {
        return IsNumber(expected) && IsNumber(actual)
            ? expected.Value<double>().Equals(actual.Value<double>())
            : expected is JValue && actual is JValue && JToken.DeepEquals(expected, actual);
    }

    private static bool IsNumber(JToken token)
    {
        return token.Type is JTokenType.Integer or JTokenType.Float;
    }

    private static string Member(string path, string name)
    {
        return path.Length == 0 ? name : $"{path}.{name}";
    }

    private static string Print(JToken token)
    {
        return token.ToString(Formatting.None);
    }
}
