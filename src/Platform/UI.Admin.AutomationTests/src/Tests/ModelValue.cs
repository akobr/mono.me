using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests;

// The rule of a value in a test's model that its type cannot say, such as a second value that must differ from the first.
// A record states it at the property, so that whoever edits only the JSON learns it:
//
//     public string NewValue { get; } = ModelValue.Require(NewValue, NewValue != Value, "must differ from value");
//
// A wrong value then fails every run at the model, also the target-free check (ScenarioModelsCheck), with the file, the
// variant and the rule. A rule is for a value that would let the test pass without its check, create something that
// nothing cleans up, or fail as if the product were wrong; a value that fails at its own step with a clear message needs
// none. The record is bound twice, with the placeholders of the JSON file and with the values of the run (Fill), so a rule
// must hold for both.
internal static class ModelValue
{
    // value itself, or an exception that names it as the JSON does. rule: what it must be, behind the name.
    public static T Require<T>(T value, bool holds, string rule, [CallerArgumentExpression(nameof(value))] string name = "")
    {
        return holds ? value : throw new ArgumentException($"{JsonNamingPolicy.CamelCase.ConvertName(name)} {rule}; it is {JsonSerializer.Serialize(value)}.");
    }

    // Whether no two of the documents, or of the parts of them, are equal.
    public static bool Differ(params JsonNode?[] documents)
    {
        return documents.Index().All(one => documents.Take(one.Index).All(other => !JsonNode.DeepEquals(one.Item, other)));
    }
}
