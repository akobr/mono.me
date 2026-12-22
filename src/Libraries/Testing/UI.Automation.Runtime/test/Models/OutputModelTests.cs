using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models;

// The output model on its own: what an observation keeps, and the rules Build applies once at the end.
public sealed class OutputModelTests
{
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly List<string> warnings = [];
    private readonly PlaceholderMap placeholders = new();

    [Fact]
    public void Build_HidesASecret_AndNamesAValue_ThatWereRegisteredAfterTheObservation()
    {
        var model = Model();
        model.Observe("token", "tok-123456 of acme-2");
        model.ObserveCommand(new CommandOutput("sform org show acme-2", 0, "acme-2 uses tok-123456\n", string.Empty));

        placeholders.Set("org", "acme-2");
        var steps = model.Build(Redact("tok-123456"), placeholders);

        Json(steps.ShouldHaveSingleItem()).ShouldBe("""{"token":{"kind":"value","value":"*** of <org>"},"sform org show <org>":{"kind":"command","exitCode":0,"stdout":["<org> uses ***"]}}""");
        steps[0].Index.ShouldBe(0);
        steps[0].Title.ShouldBe(OutputModel.PreparationTitle);
    }

    [Fact]
    public void Build_KeepsEveryStepAfterThePreparation_AlsoAnEmptyOne_AndLeavesOutAnEmptyPreparation()
    {
        var model = Model();
        model.Step(new RecordedStep(1, 3, "Open the form", null));
        model.Step(new RecordedStep(2, null, "Save it at 2026-10-31T14:25:00Z", null));
        model.Observe("saved", true);

        var steps = model.Build(Redact(), placeholders);

        steps.Select(step => (step.Index, step.CaseStep, step.Title)).ShouldBe([(1, (int?)3, "Open the form"), (2, (int?)null, "Save it at <time>")]);
        steps[0].Observations.Count.ShouldBe(0);
        Json(steps[1]).ShouldBe("""{"saved":{"kind":"value","value":true}}""");
    }

    [Fact]
    public void Build_RunsOnce_AndReturnsTheSameSteps()
    {
        var model = Model();
        model.Observe("first", 1);
        var built = model.Build(Redact(), placeholders);

        placeholders.Set("one", "1111");
        model.Build(Redact("1"), placeholders).ShouldBeSameAs(built);
    }

    [Fact]
    public void Close_IgnoresLaterStepsAndCommands_WithoutAWarning_AndWarnsOnceForALaterObservation()
    {
        var model = Model();
        model.Observe("before", 1);
        model.Close();

        model.Step(new RecordedStep(1, 1, "Too late", null));
        model.ObserveCommand(new CommandOutput("sform clean", 0, "done", string.Empty));
        warnings.ShouldBeEmpty();
        model.Observe("after", 2);
        model.Observe("after", 3);

        model.IsClosed.ShouldBeTrue();
        Json(model.Build(Redact(), placeholders).ShouldHaveSingleItem()).ShouldBe("""{"before":{"kind":"value","value":1}}""");
        warnings.ShouldBe(["an observation after the end of the test's steps is ignored (does the test go on after its end?)."]);
    }

    [Fact]
    public void Build_CutsALongName_WithAHashOfTheWholeName_ThatIsTheSameInEveryRun()
    {
        var name = "Check " + string.Concat(Enumerable.Repeat("the annotation of the organization and its descendants, ", 3)).Trim();
        var first = Model();
        var second = Model();
        first.Observe(name, 1);
        second.Observe($"  {name}\n", 1);

        var cut = first.Build(Redact(), placeholders).Single().Observations.Single().Key;

        cut.Length.ShouldBe(120);
        cut.ShouldBe($"{name[..111]}…cbcaf365");
        second.Build(Redact(), placeholders).Single().Observations.Single().Key.ShouldBe(cut);
    }

    [Fact]
    public void Build_NumbersANameUsedAgainInTheStep_AndAPropertyNameThatBecomesEqual()
    {
        var model = Model();
        model.Observe("key", "first");
        model.Observe("key", "second");
        model.Observe("acme-2", 1);
        model.Observe("<org>", 2);
        model.Observe("names", new JsonObject { ["acme-2"] = 1, ["<org>"] = 2 });

        placeholders.Set("org", "acme-2");
        var observations = model.Build(Redact(), placeholders).Single().Observations;

        observations.Select(pair => pair.Key).ShouldBe(["key", "key #2", "<org>", "<org> #2", "names"]);
        Json(observations["names"]).ShouldBe("""{"kind":"value","value":{"<org>":1,"<org> #2":2}}""");
    }

    [Fact]
    public void Build_KeepsAStringOfOneLine_AndMakesAStringOfSeveralLinesItsLines()
    {
        var model = Model();
        model.Observe("one", "one line\n");
        model.Observe("two", "first\r\nsecond\n");
        model.Observe("nested", new { Text = "a\nb", Count = 2 });

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        observations["one"]!["value"]!.GetValue<string>().ShouldBe("one line\n");
        observations["two"]!["value"]!.ToJsonString().ShouldBe("""["first","second"]""");
        observations["nested"]!["value"]!.ToJsonString().ShouldBe("""{"text":["a","b"],"count":2}""");
    }

    [Fact]
    public void Build_EndsALineOnlyAtCrLfLfAndCr_NotAtAFormFeedNelOrASeparator()
    {
        var model = Model();
        model.ObserveCommand(new CommandOutput("run", 0, "page1\fpage2\u2028x\rlast\r\n", string.Empty));
        model.Observe("value", "a\u0085b\u2029c");
        model.Observe("two\r\nlines\fand\u2028one", 1);

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        observations["run"]!["stdout"]!.AsArray().Select(line => line!.GetValue<string>()).ShouldBe(["page1\fpage2\u2028x", "last"]);
        observations["value"]!["value"]!.GetValue<string>().ShouldBe("a\u0085b\u2029c");
        observations.Select(pair => pair.Key).ShouldBe(["run", "value", "two lines\fand\u2028one"]);
    }

    [Fact]
    public void Build_CutsArraysAndStrings_AndCountsTheLinesLeftOut()
    {
        var model = Model(new OutputSettings { MaxLines = 2, MaxValueLength = 5 });
        model.Observe("items", new[] { 1, 2, 3, 4 });
        model.Observe("text", "abcdefgh");
        model.Observe("short", "abcde");
        model.ObserveCommand(new CommandOutput("run", 1, "a\nb\nc\n", "abcdefgh\n"));
        model.Observe("nested", new { Lines = "1\n2\n3", Items = new[] { 1, 2, 3 } });

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        Json(observations["items"]).ShouldBe("""{"kind":"value","value":[1,2],"truncated":2}""");
        Json(observations["text"]).ShouldBe("""{"kind":"value","value":"abcd…"}""");
        Json(observations["short"]).ShouldBe("""{"kind":"value","value":"abcde"}""");
        Json(observations["run"]).ShouldBe("""{"kind":"command","exitCode":1,"stdout":["a","b"],"stderr":["abcd…"],"truncated":1}""");
        Json(observations["nested"]).ShouldBe("""{"kind":"value","value":{"lines":["1","2"],"items":[1,2]},"truncated":2}""");
    }

    [Fact]
    public void ObserveCall_KeepsItsKind_AndBuildAppliesTheRulesToEveryOtherMember()
    {
        var model = Model(new OutputSettings { MaxLines = 2, MaxValueLength = 8, Normalize = [new OutputNormalizer { Pattern = @"build-\d+", Replacement = "<build>" }] });
        model.ObserveCall("GET /v1/acme-2/resolved", new JsonObject { ["kind"] = "http", ["status"] = 200, ["contentType"] = "text/plain", ["body"] = "tok-123456 build-42\nsecond\nthird" });
        model.ObserveCall("tools/call export", new JsonObject { ["kind"] = "mcp", ["error"] = "the stream ended\nwithout an answer" });
        model.Close();
        model.ObserveCall("GET /v1/clean-up", new JsonObject { ["kind"] = "http", ["status"] = 204 });

        placeholders.Set("org", "acme-2");
        var observations = model.Build(Redact("tok-123456"), placeholders).Single().Observations;

        Json(observations["GET /v1/<org>/resolved"]).ShouldBe("""{"kind":"http","status":200,"contentType":"text/pl…","body":["*** <bu…","second"],"truncated":1}""");
        Json(observations["tools/call export"]).ShouldBe("""{"kind":"mcp","error":"the stream ended without an answer"}""");
        observations.Count.ShouldBe(2);
        warnings.ShouldBeEmpty();
        Should.Throw<ArgumentException>(() => model.ObserveCall("GET /", new JsonObject { ["status"] = 200 }));
    }

    [Fact]
    public void Build_KeepsTheScreenOfACommand_AloneAndLeavesOutAnEmptyStream()
    {
        var model = Model();
        model.ObserveCommand(new CommandOutput("sform login", 0, "ignored", "ignored", "Signed in\n"));
        model.ObserveCommand(new CommandOutput("sform logout", 0, string.Empty, string.Empty));
        model.ObserveCommand(new CommandOutput(" ", 0, "x", string.Empty));

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        Json(observations["sform login"]).ShouldBe("""{"kind":"command","exitCode":0,"screen":["Signed in"]}""");
        Json(observations["sform logout"]).ShouldBe("""{"kind":"command","exitCode":0}""");
        Json(observations["command"]).ShouldBe("""{"kind":"command","exitCode":0,"stdout":["x"]}""");
    }

    [Fact]
    public void Build_NamesTimesAndGuids_ThenAppliesTheSuitesPatterns()
    {
        var model = Model(new OutputSettings { Normalize = [new OutputNormalizer { Pattern = @"v\d+(\.\d+)*", Replacement = "<version>" }] });
        model.Observe("text", "at 2026-10-31T14:25:00.123+01:00 by 0f8fad5b-d9cb-469f-a165-70867728950e of v1.2.3; x0f8fad5b-d9cb-469f-a165-70867728950e stays");

        var value = model.Build(Redact(), placeholders).Single().Observations["text"]!["value"]!.GetValue<string>();

        value.ShouldBe("at <time> by <guid> of <version>; x0f8fad5b-d9cb-469f-a165-70867728950e stays");
    }

    [Fact]
    public void Build_RecordsAPatternThatTimesOut_AsTheErrorOfItsObservation()
    {
        var model = Model(new OutputSettings { Normalize = [new OutputNormalizer { Pattern = "^(a+)+$", Replacement = "x" }] });
        model.Observe("slow", new string('a', 40) + "!");
        model.Observe("name", 1);

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        Json(observations["slow"]).ShouldStartWith("""{"kind":"value","error":"RegexMatchTimeoutException: """);
        Json(observations["name"]).ShouldBe("""{"kind":"value","value":1}""");
    }

    [Fact]
    public void Observe_RecordsAValueThatThrows_ACycle_AndNull()
    {
        var cycle = new Link();
        cycle.Next = cycle;
        var model = Model();
        model.Observe("throws", new Throwing());
        model.Observe("cycle", cycle);
        model.Observe("null", null);
        model.Observe("kind", ArtifactKind.InputModel);

        var observations = model.Build(Redact(), placeholders).Single().Observations;

        Json(observations["throws"]).ShouldBe("""{"kind":"value","error":"InvalidOperationException: no value"}""");
        var error = observations["cycle"]!["error"]!.GetValue<string>();
        error.ShouldStartWith("JsonException: A possible object cycle was detected.");
        error.Length.ShouldBeLessThanOrEqualTo(200);
        Json(observations["null"]).ShouldBe("""{"kind":"value","value":null}""");
        Json(observations["kind"]).ShouldBe("""{"kind":"value","value":"InputModel"}""");
    }

    [Fact]
    public void Observe_KeepsTheValueAsItWasAtTheCall()
    {
        var node = new JsonObject { ["state"] = "draft" };
        var list = new List<string> { "a" };
        var model = Model();
        model.Observe("node", node);
        model.Observe("list", list);

        node["state"] = "published";
        list.Add("b");

        var observations = model.Build(Redact(), placeholders).Single().Observations;
        observations["node"]!["value"]!.ToJsonString().ShouldBe("""{"state":"draft"}""");
        observations["list"]!["value"]!.ToJsonString().ShouldBe("""["a"]""");
    }

    [Fact]
    public void Observe_RefusesALocatorATaskAndAnEmptyName_AlsoWhileTheModelIsOff()
    {
        foreach (var model in new[] { Model(), Model(new OutputSettings { Enabled = false }), Model(enabled: false) })
        {
            Should.Throw<ArgumentException>(() => model.Observe("row", Mock.Of<ILocator>())).Message.ShouldStartWith("An ILocator is observed by its ARIA snapshot: use ObserveAsync.");
            Should.Throw<ArgumentException>(() => model.Observe("task", Task.FromResult(1))).Message.ShouldStartWith("A task is no value: await it, then observe its result.");
            Should.Throw<ArgumentException>(() => model.Observe("value task", ValueTask.FromResult(1))).Message.ShouldStartWith("A task is no value");
            Should.Throw<ArgumentException>(() => model.Observe("value task", default(ValueTask)));
            Should.Throw<ArgumentException>(() => model.Observe(" ", 1));
        }
    }

    [Fact]
    public async Task Model_KeepsNothing_WhenOutputIsOff_OrTheScopeIsNotRecorded()
    {
        var locator = new Mock<ILocator>(MockBehavior.Strict);
        foreach (var model in new[] { Model(new OutputSettings { Enabled = false }), Model(enabled: false) })
        {
            model.Step(new RecordedStep(1, 1, "Open the form", null));
            model.Observe("value", 1);
            model.ObserveCommand(new CommandOutput("sform", 0, "x", string.Empty));
            await model.ObserveAsync("row", locator.Object);

            model.IsEnabled.ShouldBeFalse();
            model.Build(Redact(), placeholders).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task ObserveAsync_RecordsTheSnapshotOfTheLocator_WithItsPasswordsMasked()
    {
        var locator = Locator(1, "- textbox \"Password\": S3cret-Pa55\n- button \"Sign in\"", ["S3cret-Pa55"]);
        var model = Model();

        await model.ObserveAsync("form", locator.Object);

        Json(model.Build(Redact(), placeholders).Single().Observations["form"]).ShouldBe("""{"kind":"aria","aria":["- textbox \"Password\": ***","- button \"Sign in\""]}""");
    }

    [Fact]
    public async Task ObserveAsync_RecordsTheErrorOfALocatorThatMatchesNothing()
    {
        var locator = Locator(0, "- button", []);
        var model = Model();

        await model.ObserveAsync("dialog", locator.Object);

        Json(model.Build(Redact(), placeholders).Single().Observations["dialog"]).ShouldBe("""{"kind":"aria","error":"InvalidOperationException: the locator matches no element."}""");
        locator.Verify(current => current.AriaSnapshotAsync(It.IsAny<LocatorAriaSnapshotOptions?>()), Times.Never);
    }

    private static Func<string?, string> Redact(params string[] secrets)
    {
        return text =>
        {
            var result = text ?? string.Empty;
            foreach (var secret in secrets)
            {
                result = result.Replace(secret, "***", StringComparison.Ordinal);
            }

            return result;
        };
    }

    private static string Json(OutputStep step)
    {
        return step.Observations.ToJsonString(Relaxed);
    }

    private static string Json(JsonNode? node)
    {
        return node.ShouldNotBeNull().ToJsonString(Relaxed);
    }

    // A locator whose count, password values and snapshot are given; its First is itself.
    private static Mock<ILocator> Locator(int count, string snapshot, string?[] passwords)
    {
        var fields = new Mock<ILocator>();
        fields.Setup(current => current.EvaluateAllAsync<string?[]>(AriaSnapshots.PasswordValues, It.IsAny<object?>())).ReturnsAsync(passwords);

        var locator = new Mock<ILocator>();
        locator.Setup(current => current.CountAsync()).ReturnsAsync(count);
        locator.SetupGet(current => current.First).Returns(() => locator.Object);
        locator.Setup(current => current.Locator(AriaSnapshots.PasswordFields, It.IsAny<LocatorLocatorOptions?>())).Returns(fields.Object);
        locator.Setup(current => current.AriaSnapshotAsync(It.IsAny<LocatorAriaSnapshotOptions?>())).ReturnsAsync(snapshot);
        return locator;
    }

    private OutputModel Model(OutputSettings? settings = null, bool enabled = true)
    {
        return new OutputModel(settings ?? new OutputSettings(), enabled, time, warnings.Add);
    }

    private sealed class Throwing
    {
        public string Value => throw new InvalidOperationException("no value");
    }

    private sealed class Link
    {
        public Link? Next { get; set; }
    }
}
