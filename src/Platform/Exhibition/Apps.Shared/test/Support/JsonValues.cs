using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// Values of the answers of an application, compared as the SPA compares them: a number by its value (27 is 27.0), an
// array as a whole and in order, an object member by member whatever their order.
internal static class JsonValues
{
    // The member at a path of names in dots, or null when a step of the path is missing.
    public static JsonElement? At(JsonElement root, string path)
    {
        var current = root;

        foreach (var name in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return null;
            }
        }

        return current;
    }

    // The value of a tenant at a path of an effect: "status" is the tenant's status, anything else a path of its
    // settings. Null for a tenant without settings or without the path.
    public static JsonElement? OfTenant(JsonElement tenant, string path)
    {
        return path == "status" ? At(tenant, path) : At(tenant, $"settings.{path}");
    }

    // Whether an object has the member, also inside an expression, which takes no "out".
    public static bool Has(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out _);
    }

    public static bool AreEqual(JsonElement left, JsonElement right)
    {
        return Differences(left, right, string.Empty).Count == 0;
    }

    // The paths, in dots, of the members that are not the same in both. An array that differs is one difference.
    public static IReadOnlyList<string> Differences(JsonElement left, JsonElement right, string path = "")
    {
        var differences = new List<string>();
        Compare(left, right, path, differences);
        return differences;
    }

    public static string Print(JsonElement? value)
    {
        return value is { } element ? element.GetRawText() : "nothing";
    }

    private static void Compare(JsonElement left, JsonElement right, string path, List<string> differences)
    {
        if (left.ValueKind == JsonValueKind.Object && right.ValueKind == JsonValueKind.Object)
        {
            var names = left.EnumerateObject().Select(member => member.Name)
                .Concat(right.EnumerateObject().Select(member => member.Name))
                .Distinct(StringComparer.Ordinal);

            foreach (var name in names)
            {
                var memberPath = path.Length == 0 ? name : $"{path}.{name}";

                if (left.TryGetProperty(name, out var leftMember) && right.TryGetProperty(name, out var rightMember))
                {
                    Compare(leftMember, rightMember, memberPath, differences);
                }
                else
                {
                    differences.Add(memberPath);
                }
            }

            return;
        }

        if (!AreSame(left, right))
        {
            differences.Add(path);
        }
    }

    private static bool AreSame(JsonElement left, JsonElement right)
    {
        if (left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number)
        {
            return left.TryGetDecimal(out var leftNumber) && right.TryGetDecimal(out var rightNumber)
                ? leftNumber == rightNumber
                : left.GetDouble().Equals(right.GetDouble());
        }

        if (left.ValueKind != right.ValueKind)
        {
            return false;
        }

        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Array => left.GetArrayLength() == right.GetArrayLength()
                && left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => AreEqual(pair.First, pair.Second)),
            JsonValueKind.Object => AreEqual(left, right),
            _ => true,
        };
    }
}
