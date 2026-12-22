using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models;

public sealed class PlaceholderMapTests
{
    private const string Key = "rst.cli-20261220-101500-k3x9-1f2e-dolor";

    [Fact]
    public void Set_ReplacesTheAutomaticName_AndTheNextNumberStays()
    {
        var map = new PlaceholderMap();

        map.Next("rst", Key).ShouldBe(Key);
        map.Set("rst", Key).ShouldBe(Key);
        map.Next("rst", "rst.cli-20261220-101500-k3x9-2a3b-amet");

        map.Values.ShouldBe(new Dictionary<string, string> { ["<rst>"] = Key, ["<rst-2>"] = "rst.cli-20261220-101500-k3x9-2a3b-amet" });
        map.Normalize($"get {Key}").ShouldBe("get <rst>");
    }

    [Fact]
    public void Next_OfAValueWithAName_KeepsTheName_AndUsesNoNumber()
    {
        var map = new PlaceholderMap();
        map.Set("rst", Key);

        map.Next("rst", Key).ShouldBe(Key);
        map.Next("rst", "rst.other-value");

        map.Values.Keys.ShouldBe(["<rst>", "<rst-1>"]);
    }

    [Fact]
    public void Next_SkipsANumberThatIsTheTestsOwnName()
    {
        var map = new PlaceholderMap();
        map.Set("unt-1", "unt.first-value");

        map.Next("unt", "unt.second-value");

        map.Values.ShouldBe(new Dictionary<string, string> { ["<unt-1>"] = "unt.first-value", ["<unt-2>"] = "unt.second-value" });
    }

    [Fact]
    public void TwoNamesFromSet_BothFill_AndTheFirstNormalizes()
    {
        var map = new PlaceholderMap();
        map.Set("rst", Key);
        map.Set("configured", Key);

        map.Fill("<rst> <configured>").ShouldBe($"{Key} {Key}");
        map.Normalize(Key).ShouldBe("<rst>");
    }

    [Fact]
    public void ANameSetTwice_FillsWithTheLaterValue_AndBothNormalize()
    {
        var map = new PlaceholderMap();
        map.Set("home", "C:/work/home-1");
        map.Set("home", "C:/work/home-2");

        map.Fill("<home>").ShouldBe("C:/work/home-2");
        map.Values.ShouldBe(new Dictionary<string, string> { ["<home>"] = "C:/work/home-2" });
        map.Normalize("C:/work/home-1 C:/work/home-2").ShouldBe("<home> <home>");
    }

    [Fact]
    public void Set_NormalizesTheFormsOfAValue()
    {
        var map = new PlaceholderMap();
        map.Set("work", @"C:\work\run", "C:/work/run");

        map.Normalize(@"C:\work\run and C:/work/run").ShouldBe("<work> and <work>");
        map.Fill("<work>").ShouldBe(@"C:\work\run");
    }

    [Fact]
    public void AValueUnderFourCharacters_Fills_AndNeverNormalizes()
    {
        var map = new PlaceholderMap();
        map.Set("size", "abc");

        map.Fill("<size>").ShouldBe("abc");
        map.Values.ShouldContainKey("<size>");
        map.Normalize("abc abcd").ShouldBe("abc abcd");
    }

    [Fact]
    public void TheTargetsNameDefault_Fills_AndNeverNormalizes()
    {
        var map = new PlaceholderMap();
        map.SetTarget("view", "default");

        map.Fill("-v <view>").ShouldBe("-v default");
        map.Normalize("-v default").ShouldBe("-v default");
    }

    [Fact]
    public void ATargetsName_IsReplacedAsAWholeTokenOnly()
    {
        var map = new PlaceholderMap();
        map.SetTarget("project", "automation");
        map.SetTarget("organization", "cli-tests");

        map.Normalize("-p cli-tests.automation in sform-automation, automation_x and automations")
            .ShouldBe("-p <organization>.<project> in sform-automation, automation_x and automations");
    }

    [Fact]
    public void ANameOfTheTest_IsReplacedInsideAWord()
    {
        var map = new PlaceholderMap();
        map.Set("run", "20261220-101500-k3x9");

        map.Normalize("cli-20261220-101500-k3x9-p").ShouldBe("cli-<run>-p");
    }

    [Fact]
    public void Normalize_ReplacesTheLongestValueFirst()
    {
        var map = new PlaceholderMap();
        map.Set("run", "20261220-101500-k3x9");
        map.Set("rst", "rst.cli-20261220-101500-k3x9-1f2e");

        map.Normalize("rst.cli-20261220-101500-k3x9-1f2e of 20261220-101500-k3x9").ShouldBe("<rst> of <run>");
    }

    [Fact]
    public void Normalize_IsOnePass_SoAPlaceholderItWroteIsNotReplacedAgain()
    {
        // "project" is no name of the target, so it would match inside "<disposable-project>" in a second pass.
        var map = new PlaceholderMap();
        map.Set("disposable-project", "cli-20261220-p-ipsum");
        map.Set("word", "project");

        map.Normalize("-p cli-20261220-p-ipsum and project").ShouldBe("-p <disposable-project> and <word>");
    }

    [Fact]
    public void Normalize_IsOrdinal()
    {
        var map = new PlaceholderMap();
        map.Set("label", "Nightly");

        map.Normalize("nightly Nightly").ShouldBe("nightly <label>");
    }

    [Fact]
    public void Fill_LeavesAnUnknownName_AndLogsItOnce()
    {
        var warnings = new List<string>();
        var map = new PlaceholderMap(warnings.Add, "Models.json: Restore[0] (type)");

        map.Fill("<nope> <nope> <time>").ShouldBe("<nope> <nope> <time>");
        map.Fill("<nope>");

        warnings.ShouldBe(
        [
            "Models.json: Restore[0] (type): <nope> is no placeholder of the test, so it stays as it is.",
            "Models.json: Restore[0] (type): <time> is no placeholder of the test, so it stays as it is.",
        ]);
    }

    [Fact]
    public void FillOfARecord_FillsEveryStringAndPropertyName_IntoANewInstance()
    {
        var map = new PlaceholderMap();
        map.Set("rst", Key);
        var declared = new FilledModel(
            SampleKind.Annotation,
            "<rst>",
            ["<rst>", "plain"],
            new Dictionary<string, string> { ["<rst>"] = "of <rst>" },
            JsonNode.Parse("""{ "<rst>": ["<rst>", 1, true, null] }""")!.AsObject(),
            3);

        var filled = map.Fill(declared);

        filled.ShouldNotBeSameAs(declared);
        filled.Kind.ShouldBe(SampleKind.Annotation);
        filled.Key.ShouldBe(Key);
        filled.Keys.ShouldBe([Key, "plain"]);
        filled.Names.ShouldBe(new Dictionary<string, string> { [Key] = $"of {Key}" });
        filled.Document.ToJsonString().ShouldBe($$"""{"{{Key}}":["{{Key}}",1,true,null]}""");
        filled.Count.ShouldBe(3);
        declared.Key.ShouldBe("<rst>");
    }

    [Fact]
    public void FillOfARecord_RefusesTwoPropertyNamesThatBecomeOne()
    {
        var map = new PlaceholderMap(location: "Models.json: Restore[0] (type)");
        map.Set("rst", Key);
        var declared = new FilledModel(SampleKind.Type, "x", [], new Dictionary<string, string> { ["<rst>"] = "a", [Key] = "b" }, [], 1);

        var exception = Should.Throw<ScenarioModelException>(() => map.Fill(declared));

        exception.Message.ShouldBe($"Models.json: Restore[0] (type): $.names: the keys <rst> and {Key} are both {Key} when filled.");
    }

    [Fact]
    public void FillOfARecord_StartsItsProblemWithTheTypesName_WithoutALocation()
    {
        var map = new PlaceholderMap();
        map.Set("rst", Key);
        var declared = new FilledModel(SampleKind.Type, "x", [], new Dictionary<string, string> { [Key] = "a", ["<rst>"] = "b" }, [], 1);

        Should.Throw<ScenarioModelException>(() => map.Fill(declared)).Message.ShouldStartWith("FilledModel: $.names: ");
    }

    [Fact]
    public void FillOfARecord_GivesARefusalOfTheFilledRecord_WithTheLocation()
    {
        var map = new PlaceholderMap(location: "Models.json: Restore[0] (type)");
        map.Set("rst", Key);

        var exception = Should.Throw<ScenarioModelException>(() => map.Fill(new ShortKey("<rst>")));

        exception.Problems.ShouldHaveSingleItem().ShouldStartWith("Models.json: Restore[0] (type): ShortKey refused the model: ArgumentOutOfRangeException: ");
    }

    [Fact]
    public void FillOfARecord_RefusesJson_UseFillJson()
    {
        var map = new PlaceholderMap();
        using var document = JsonDocument.Parse("{}");

        Should.Throw<ArgumentException>(() => map.Fill(new JsonObject())).Message.ShouldContain("use FillJson");
        Should.Throw<ArgumentException>(() => map.Fill<JsonNode>(new JsonArray())).Message.ShouldContain("use FillJson");
        Should.Throw<ArgumentException>(() => map.Fill(document)).Message.ShouldContain("use FillJson");
        Should.Throw<ArgumentException>(() => map.Fill(document.RootElement)).Message.ShouldContain("use FillJson");
    }

    [Fact]
    public void FillJson_FillsACopy()
    {
        var map = new PlaceholderMap();
        map.Set("rst", Key);
        var document = JsonNode.Parse("""{ "key": "<rst>", "<rst>": { "list": ["<rst>"] } }""")!;

        var filled = map.FillJson(document);

        filled.ToJsonString().ShouldBe($$$"""{"key":"{{{Key}}}","{{{Key}}}":{"list":["{{{Key}}}"]}}""");
        document.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ShouldBe("""{"key":"<rst>","<rst>":{"list":["<rst>"]}}""");
    }

    [Theory]
    [InlineData("<rst>", "without the angle brackets")]
    [InlineData("1rst", "no placeholder name")]
    [InlineData("rst_1", "no placeholder name")]
    [InlineData(" ", "")]
    public void Set_RefusesAWrongName(string name, string message)
    {
        Should.Throw<ArgumentException>(() => new PlaceholderMap().Set(name, Key)).Message.ShouldContain(message);
    }

    [Fact]
    public void Set_And_Next_RefuseAnEmptyValue()
    {
        Should.Throw<ArgumentException>(() => new PlaceholderMap().Set("rst", string.Empty));
        Should.Throw<ArgumentException>(() => new PlaceholderMap().Set("rst", Key, string.Empty));
        Should.Throw<ArgumentException>(() => new PlaceholderMap().Next("rst", string.Empty));
        Should.Throw<ArgumentException>(() => new PlaceholderMap().Next("<rst>", Key)).Message.ShouldContain("without the angle brackets");
    }

    [Fact]
    public void Values_AreInTheOrderOfRegistration()
    {
        var map = new PlaceholderMap();
        map.SetTarget("organization", "cli-tests");
        map.Set("run", "20261220-101500-k3x9");
        map.Next("rst", Key);
        map.Set("organization", "other");

        map.Values.Keys.ShouldBe(["<organization>", "<run>", "<rst-1>"]);
        map.Values["<organization>"].ShouldBe("other");
    }

    [Fact]
    public void TheMap_IsSafeForConcurrentUse()
    {
        var map = new PlaceholderMap();

        Parallel.For(0, 200, index =>
        {
            map.Next("kv", $"kv.value-{index:D3}");
            map.Normalize($"kv.value-{index:D3}");
        });

        map.Values.Count.ShouldBe(200);
        map.Values.Keys.Order(StringComparer.Ordinal).ShouldBe(Enumerable.Range(1, 200).Select(number => $"<kv-{number}>").Order(StringComparer.Ordinal));
    }

    // A record whose constructor refuses a key over 10 characters.
    private sealed record ShortKey
    {
        public ShortKey(string key)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, 10, nameof(key));
            Key = key;
        }

        public string Key { get; }
    }

    private sealed record FilledModel(
        SampleKind Kind,
        string Key,
        IReadOnlyList<string> Keys,
        IReadOnlyDictionary<string, string> Names,
        JsonObject Document,
        int Count);
}
