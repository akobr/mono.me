using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// One variant of a test method in the JSON models of its class: its place in the file (Index counts from 0 in the
// method's array of variants, or in its $variants), its descriptors ($name, $case, $labels, $skip) and its model: the
// method's $shared keys with the variant's own keys over them, without the descriptors.
// DisplayName, "<Method>(<Name>)", names the test and, through it, its id. Case is the variant's only case link, in
// place of the method's and the class's [TestCase], when the file gives one.
public sealed record ScenarioVariant(
    string Source,
    string Method,
    int Index,
    string Name,
    TestCaseLink? Case,
    IReadOnlyList<string> Labels,
    string? Skip,
    JsonElement Model)
{
    // camelCase names matched in any case, no unknown or repeated key, every required constructor parameter, no null for
    // a non-nullable property, enum values as names and numbers as numbers. PlaceholderMap.Fill binds by them too.
    internal static readonly JsonSerializerOptions BindOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public string DisplayName => $"{Method}({Name})";

    // "sha256:" and the lower-case hex digits of the merged model's canonical JSON (CanonicalJson): the keys of every
    // object sorted by ordinal, arrays in their order, no whitespace, strings written by one encoder. The order of the keys
    // and a comment do not change it, nor whether a key comes from $shared; a number keeps its text, so 1.0 and 1 have
    // different hashes. The descriptors are not part of the model.
    public string ModelHash => CanonicalJson.HashOf(Model);

    // "SchemaRestoreTests.json: Schema_Restore[1] (annotation)", the start of each problem of the variant.
    internal string Location => $"{Source}: {Method}[{Index}] ({Name})";

    // The model as an instance of the test's parameter type, an immutable record. Any failure is a ScenarioModelException
    // with the variant, so that a reader collects it with the other problems: a value of the model with its JSON path in
    // the model, without the line numbers of System.Text.Json, which count in the model and not in the file; a type that
    // System.Text.Json cannot bind (no usable constructor, a constructor parameter that binds to no property, two
    // properties of one JSON name); and an exception of the model's own code, such as a constructor that checks a value.
    public object Bind(Type modelType)
    {
        ArgumentNullException.ThrowIfNull(modelType);
        return Deserialize(modelType, Location, () => Model.Deserialize(modelType, BindOptions));
    }

    public T Bind<T>()
    {
        return (T)Bind(typeof(T));
    }

    // Binds JSON by BindOptions (deserialize does it), with each failure as a ScenarioModelException whose problem starts
    // with location; one that deserialize throws itself passes as it is.
    internal static object Deserialize(Type modelType, string location, Func<object?> deserialize)
    {
        object? model;
        try
        {
            model = deserialize();
        }
        catch (ScenarioModelException)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new ScenarioModelException([$"{location}: {exception.Path ?? "$"}: {OneLine(WithoutPosition(exception.Message))}"], exception);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            throw new ScenarioModelException([$"{location}: {modelType.Name} cannot be bound: {OneLine(WithoutPosition(exception.Message))}"], exception);
        }
        catch (Exception exception)
        {
            // Reflection without emitted code wraps the constructor's exception.
            var thrown = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            throw new ScenarioModelException([$"{location}: {modelType.Name} refused the model: {thrown.GetType().Name}: {OneLine(thrown.Message)}"], thrown);
        }

        return model ?? throw new ScenarioModelException([$"{location}: the model binds to null."]);
    }

    // System.Text.Json ends a message with " Path: $.kind | LineNumber: 0 | BytePositionInLine: 9."
    private static string WithoutPosition(string message)
    {
        var position = message.LastIndexOf(" Path: ", StringComparison.Ordinal);
        if (position < 0)
        {
            position = message.LastIndexOf(" LineNumber: ", StringComparison.Ordinal);
        }

        return position < 0 ? message : message[..position].TrimEnd(' ', '|');
    }

    // A problem is one line: "Actual value was -1." of an ArgumentOutOfRangeException joins its first line.
    private static string OneLine(string message)
    {
        return message.ReplaceLineEndings(" ").Trim();
    }
}
