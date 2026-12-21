using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Schemas;

// The restore of an earlier version of a schema, one test for the three kinds of schema: sform story schema type,
// annotation and descendant restore. Its variants come from SchemaRestoreTests.json, one per kind and each with the
// Testiny case of its kind (the rows stay under the headings of SchemaTypeTests, SchemaAnnotationTests and
// SchemaDescendantTests in the catalogue). The file also holds the data a variant creates: its annotations, the two
// versions of the schema, its address and the configuration, with the keys as <rst> and <unt>, which the test names and
// fills in. Every variant works in a disposable project of its own (mode P), where the schemas start at version 1.
[Area(Area.Schemas)]
public sealed class SchemaRestoreTests : CliTest
{
    // The variants of Schema_Restore (JsonModels): type, annotation and descendant.
    public static IEnumerable<TestDataRow<SchemaRestoreModel>> Kinds()
        => JsonModels.Read<SchemaRestoreModel>(typeof(SchemaRestoreTests), nameof(Schema_Restore));

    // SCH-TYP-06: schema type restore --version stores an earlier version; configurations that break it need -f.
    // SCH-ANN-06: schema annotation restore --version stores an earlier version; a configuration that breaks it needs -f.
    // SCH-DSC-06: schema descendant restore --version stores an earlier version; a configuration that breaks it needs -f.
    // The schema of the kind (type: the type schema of unt; annotation: the schema of <rst>; descendant: the descendant
    // schema of unt below <rst>) requires req (version 1 of the model), then does not (version 2), and the annotation it
    // applies to (a unit <unt> of <rst> for type and descendant, <rst> for annotation) gets the model's configuration
    // {a: 1}. schema <kind> restore <address> --version 1 ends with 2 and names that annotation (<view>), and version 2
    // stays the current one; with -f it says "Restored v1 of <subject> as v3."; --version 3 says "v3 is already the
    // current version of <subject>." and ends with 42; --version 2 says "Restored v2 of <subject> as v4.", and --version 1
    // --force "Restored v1 of <subject> as v5."; get then returns version 5 with the content of version 1. The address is
    // unt, <rst> or <rst> unt, and the subject "the schema for 'unt'", "the schema for '<rst>'" or "the schema for 'unt'
    // under '<rst>'".
    [Test]
    [MethodDataSource(nameof(Kinds))]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("story schema type restore", "arg0", "--version", "-f", "--force", Variant = "type")]
    [Covers("story schema annotation restore", "arg0", "--version", "-f", "--force", Variant = "annotation")]
    [Covers("story schema descendant restore", "arg0", "arg1", "--version", "-f", "--force", Variant = "descendant")]
    public async Task Schema_Restore(SchemaRestoreModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        await CreateDisposableProjectAsync();
        var rst = Placeholders.Set("rst", CliData.ResponsibilityKey());
        if (declared.Kind != SchemaKind.Annotation)
        {
            Placeholders.Set("unt", CliData.UnitKeyOf(rst));
        }

        var model = Fill(declared);
        var target = SchemaTarget.Of(model.Kind, rst);
        foreach (var key in model.Annotations)
        {
            (await Sform(InProject("story", "set", key))).ShouldSucceed();
        }

        await WriteFileAsync("requires-req.json", model.Schemas.V1.ToJsonString());
        await WriteFileAsync("s.json", model.Schemas.V2.ToJsonString());
        (await Sform(Schema("set", "-i", "requires-req.json"))).ShouldSucceed().ShouldHaveVersion(1);
        (await Sform(Schema("set", "-i", "s.json"))).ShouldSucceed().ShouldHaveVersion(2);
        (await Sform(InProject(["story", "config", "set", model.Configured, .. InlineProperties(model.Configuration)]))).ShouldSucceed();

        await Step(1, $"Run sform story schema {target.Noun} restore --version 1");
        (await Sform(Restore("1"))).ShouldRefuseForConfiguration(model.Configured, View);
        (await Sform(Schema("get"))).ShouldSucceed().ShouldHaveVersion(2);

        await Step(2, $"Run sform story schema {target.Noun} restore --version 1 -f");
        (await Sform(Restore("1", "-f"))).ShouldSucceed().ShouldContain($"Restored v1 of {target.Subject} as v3.");

        await Step(3, $"Run sform story schema {target.Noun} restore --version 3");
        (await Sform(Restore("3"))).ShouldExitWith(CliExit.NoWorkNeeded).ShouldContain($"v3 is already the current version of {target.Subject}.");

        await Step(4, $"Run sform story schema {target.Noun} restore --version 2, then --version 1 --force");
        (await Sform(Restore("2"))).ShouldSucceed().ShouldContain($"Restored v2 of {target.Subject} as v4.");
        (await Sform(Restore("1", "--force"))).ShouldSucceed().ShouldContain($"Restored v1 of {target.Subject} as v5.");

        (await Sform(Schema("get"))).ShouldSucceed().ShouldPrintSchema(model.Schemas.V1.ToJsonString(), 5);

        // sform story schema <noun> <command> <address> <options>, in the project of the test.
        string[] Schema(string command, params string[] options) => InProject(["story", "schema", target.Noun, command, .. model.Address, .. options]);

        string[] Restore(string version, params string[] options) => Schema("restore", ["--version", version, .. options]);
    }

    // -x <name>=<value> for each top-level property of a configuration, as sform's inline properties take it: the value
    // must be a scalar (a string as its text, a number or a boolean as its JSON); a nested value throws.
    private static List<string> InlineProperties(JsonObject configuration)
    {
        var arguments = new List<string>();
        foreach (var (name, value) in configuration)
        {
            var text = value?.GetValueKind() switch
            {
                JsonValueKind.String => value!.GetValue<string>(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value!.ToJsonString(),
                _ => throw new ArgumentException($"The configuration's property '{name}' is {value?.ToJsonString() ?? "null"}, not a scalar; -x takes one value.", nameof(configuration)),
            };
            arguments.AddRange(["-x", $"{name}={text}"]);
        }

        return arguments;
    }

    // What sform names per kind and the model does not hold: the noun of sform story schema <noun>, and how sform names
    // the schema in its messages, which the checks expect.
    private sealed record SchemaTarget(string Noun, string Subject)
    {
        // rst: the test's responsibility, which the subject of an annotation and of a descendant schema names.
        public static SchemaTarget Of(SchemaKind kind, string rst)
        {
            return kind switch
            {
                SchemaKind.Type => new SchemaTarget("type", "the schema for 'unt'"),
                SchemaKind.Annotation => new SchemaTarget("annotation", $"the schema for '{rst}'"),
                SchemaKind.Descendant => new SchemaTarget("descendant", $"the schema for 'unt' under '{rst}'"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No kind of schema."),
            };
        }
    }
}
