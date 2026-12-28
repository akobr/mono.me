using System.Linq;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Storyteller.ConfigurationFormats;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// Which values of a resolved configuration get a mask, compared with the effective document by JSON path.
public class ConfigurationMasksTests
{
    private static readonly JObject Resolved = JObject.Parse("""{ "db": { "host": "db.local", "password": "s3cr3t-value", "port": 5432, "pin": "123", "tls": true, "blank": "  ", "empty": "" }, "added": "only-resolved" }""");
    private static readonly JObject Effective = JObject.Parse("""{ "db": { "host": "db.local", "password": "@(db.password, vault)", "port": "@config(\"/port\")", "pin": "@(db.pin, vault)", "tls": true, "blank": "  ", "empty": "" } }""");

    [Fact]
    public void Plan_UnderBound_MasksWhatResolutionProduced_FromFourCharacters()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(Resolved), ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(Effective)), MaskMode.Bound);

        plan.Masked.Select(value => value.Path).ShouldBe(["$.db.password", "$.db.port", "$.added"]);
        plan.TooShort.Select(value => value.Path).ShouldBe(["$.db.pin"]);
        plan.Data.ShouldBe(["s3cr3t-value", "5432", "only-resolved"]);
    }

    [Fact]
    public void Plan_UnderBound_WithoutTheEffectiveDocument_MasksEveryStringAndNumber()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(Resolved), null, MaskMode.Bound);

        plan.Data.ShouldBe(["db.local", "s3cr3t-value", "5432", "only-resolved"]);
        plan.TooShort.Select(value => value.Path).ShouldBe(["$.db.pin"]);
    }

    [Fact]
    public void Plan_UnderAll_MasksEveryStringAndNumber_ButNoBooleanOrBlankValue()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(Resolved), null, MaskMode.All);

        plan.Data.ShouldBe(["db.local", "s3cr3t-value", "5432", "123", "only-resolved"]);
        plan.TooShort.ShouldBeEmpty();
    }

    [Fact]
    public void Plan_UnderBound_MasksEveryLineOfAMultiLineValue_WhateverItsLength()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(JObject.Parse("""{ "key": "MIIEowIBAAKCAQEA\nAb=\n\n" }""")), null, MaskMode.Bound);

        plan.Data.ShouldBe(["MIIEowIBAAKCAQEA\nAb=\n\n", "MIIEowIBAAKCAQEA", "Ab="]);
        plan.TooShort.ShouldBeEmpty();
    }

    [Fact]
    public void Plan_MasksEveryDistinctValueOnce()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": "same-value", "b": "same-value", "c": "x\nsame-value" }""")), null, MaskMode.All);

        plan.Masked.Count.ShouldBe(3);
        plan.Data.ShouldBe(["same-value", "x\nsame-value", "x"]);
    }

    // The runner also hides the JSON escape of a mask, but properties escapes every character outside printable ASCII,
    // yaml writes control characters with upper-case hex, and env keeps them raw between double quotes.
    [Theory]
    [InlineData("properties", "Pässwort-2026", "P\\u00E4sswort-2026")]
    [InlineData("yaml", "ab\x001F-secret", "ab\\u001F-secret")]
    [InlineData("env", "a\\b\x001F-secret", "a\\\\b\x001F-secret")]
    public void Plan_WithAFile_MasksTheValueAsTheFileWritesIt(string format, string value, string written)
    {
        ConfigurationFormatNames.TryParse(format, out var parsed).ShouldBeTrue();

        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(new JObject { ["password"] = value }), null, MaskMode.Bound, parsed);

        plan.Data.ShouldBe([value, written]);
        ConfigurationFormatter.Format(new JObject { ["password"] = value }, parsed).Text.ShouldContain(written);
    }

    // A file that writes each value as it is or as its JSON escape needs no other mask.
    [Theory]
    [InlineData(null)]
    [InlineData("flat")]
    [InlineData("env")]
    [InlineData("yaml")]
    public void Plan_WithAFileThatWritesTheValueOrItsJsonEscape_AddsNoMask(string? format)
    {
        ConfigurationFormat? written = format is null ? null : ConfigurationFormatNames.TryParse(format, out var parsed) ? parsed : null;
        var values = ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": "Pässwort-2026", "b": "it's \"x\" a\\b\nline" }"""));

        var plan = ConfigurationMasks.Plan(values, null, MaskMode.Bound, written);

        plan.Data.ShouldBe(["Pässwort-2026", "it's \"x\" a\\b\nline", "it's \"x\" a\\b", "line"]);
    }

    [Fact]
    public void FindUnresolved_IsAStringWithAtThatTheEffectiveDocumentHolds()
    {
        var resolved = ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": "@(db.password, vault)", "b": "@handle", "c": "@config(\"/x\")", "d": "plain" }"""));
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": "@(db.password, vault)", "b": "@other", "d": "plain" }""")));

        ConfigurationMasks.FindUnresolved(resolved, effective).Select(value => value.Path).ShouldBe(["$.a"]);
    }

    // @config reads the document before any binding is evaluated, so it copies the expression of a bound value. The text
    // that it copies is a value, whatever it looks like.
    [Theory]
    [InlineData("\"@config(\\\"/db/password\\\")\"", "\"@db.password\"", "$.copy")]
    [InlineData("\"@[postgres://app:@config(\\\"/db/password\\\")@sql/x]\"", "\"postgres://app:@db.password@sql/x\"", "$.copy")]
    [InlineData("\"@config(\\\"/db\\\")\"", """{ "password": "@db.password", "user": "app" }""", "$.copy.password")]
    [InlineData("\"@config(\\\"/mail\\\")\"", "\"ada@db.password\"", "")]
    [InlineData("\"@db.url\"", "\"postgres://app:s3cr3t@db.password/x\"", "")]
    public void FindUnresolved_FindsTheExpressionThatConfigCopied(string expression, string copy, string expected)
    {
        var content = JObject.Parse("""{ "db": { "password": "@db.password", "user": "app" }, "mail": "ada@db.password" }""");
        content["copy"] = JToken.Parse(expression);
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(content));
        content["db"]!["password"] = "s3cr3t";
        content["copy"] = JToken.Parse(copy);

        var unresolved = ConfigurationMasks.FindUnresolved(ConfigurationMasks.ReadValues(content), effective);

        string.Join(',', unresolved.Select(value => value.Path)).ShouldBe(expected);
    }

    // The result of an object binding has other paths than its $context, and the engine may put the expression into a
    // longer text. A resolved pair may hold a text that starts with @, too.
    [Theory]
    [InlineData("""{ "db": { "password": "@db.password", "url": "postgres://app:@db.password@sql/x", "user": "app@db.passwords", "host": "sql" } }""", "$.db", "$.db.password,$.db.url")]
    [InlineData("""{ "db": { "password": "s3cr3t", "url": "postgres://app:s3cr3t@sql/x" }, "mail": "a@db.password" }""", "$.db", "")]
    [InlineData("""{ "db": { "password": "@dm1n" } }""", "$.db", "")]
    [InlineData("""{ "db": ["x", "@db.password"], "dbs": "x @db.password" }""", "$.db", "$.db[1]")]
    [InlineData("""{ "password": "@db.password" }""", "$", "$.password")]
    public void FindUnresolved_BelowAnObjectBinding_IsEveryStringWithAnExpressionOfIt(string resolved, string binding, string expected)
    {
        const string envelope = """{ "$binding": "jsone", "$definition": { "password": { "$eval": "pw" } }, "$context": { "pw": "@db.password", "host": "sql" } }""";
        var content = binding == "$" ? JObject.Parse(envelope) : new JObject { ["db"] = JObject.Parse(envelope), ["mail"] = "a@db.password" };
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(content));

        var unresolved = ConfigurationMasks.FindUnresolved(ConfigurationMasks.ReadValues(JObject.Parse(resolved)), effective);

        string.Join(',', unresolved.Select(value => value.Path)).ShouldBe(expected);
    }

    // Only what a program itself writes as an expression is one; an @ in a URL or an address is text.
    [Theory]
    [InlineData("""{ "cat": ["postgres://", { "var": "user" }, ":", { "var": "pw" }, "@", { "var": "host" }] }""", "postgres://app:s3cr3t@sql", false)]
    [InlineData("""{ "cat": ["postgres://", { "var": "user" }, ":", { "var": "pw" }, "@", { "var": "host" }] }""", "postgres://app:@db.password@sql", true)]
    [InlineData("""{ "cat": [{ "var": "user" }, "@example.com"] }""", "app@example.com", false)]
    [InlineData("\"@[\\\\@acme]\"", "@acme", false)]
    [InlineData("\"@db.${user}\"", "@db.app", true)]
    [InlineData("\"@db.${user}\"", "@dm1n", false)]
    [InlineData("""{ "$eval": "'@db.' + user" }""", "@db.app", true)]
    [InlineData("""{ "$eval": "'@db.' + user" }""", "s3cr3t", false)]
    [InlineData("\"@(db.pin, vault)\"", "@(db.pin, vault)", true)]
    [InlineData("""{ "$binding": "jlogic", "$definition": { "var": "x" }, "$context": { "x": "@db.pin" } }""", "pin @db.pin", true)]
    [InlineData("""{ "$binding": "jlogic", "$definition": { "var": "x" }, "$context": { "x": "@config(\"/pin\")" } }""", "pin @db.pin", true)]
    [InlineData("""{ "$eval": "split(pw, '.')[0]" }""", "@db", true)]
    [InlineData("""{ "$eval": "uppercase(pw)" }""", "@DB.PASSWORD", true)]
    [InlineData("""{ "$eval": "uppercase(pw)" }""", "@DM1N", false)]
    public void FindUnresolved_BelowAnObjectBinding_TellsAnExpressionFromAText(string definition, string value, bool expected)
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(new JObject
        {
            ["pin"] = "@db.pin",
            ["value"] = new JObject
            {
                ["$binding"] = "jsone",
                ["$definition"] = JToken.Parse(definition),
                ["$context"] = new JObject { ["user"] = "app", ["pw"] = "@db.password", ["host"] = "sql" },
            },
        }));

        var unresolved = ConfigurationMasks.FindUnresolved(ConfigurationMasks.ReadValues(new JObject { ["value"] = value }), effective);

        unresolved.Count.ShouldBe(expected ? 1 : 0);
    }

    [Theory]
    [InlineData("""{ "a": "@db.password", "b": { "c": "d" } }""", false)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "1 + x" }, "$context": { "x": 1, "mail": "a@b.c" } } }""", false)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@db.password" } } }""", true)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": "@db.password" } }""", false)]
    [InlineData("""{ "b": { "$binding": "jlogic", "$definition": { "cat": ["postgres://", { "var": "user" }, "@", { "var": "host" }] }, "$context": { "user": "app", "host": "sql" } } }""", false)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": { "$binding": "jsone", "$definition": "@db.password" } } } }""", true)]
    public void HasObjectBindingWithExpression_IsAboutWhatTheEngineGetsOrWrites(string content, bool expected)
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(JObject.Parse(content)));

        ConfigurationMasks.HasObjectBindingWithExpression(effective).ShouldBe(expected);
    }

    // An object with another $binding is stored data.
    [Fact]
    public void FindUnresolved_OfAnOrdinaryObject_IgnoresItsBindingProperty()
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": { "$binding": "manual", "x": "@(\"@ada\")" } }""")));

        ConfigurationMasks.FindUnresolved(ConfigurationMasks.ReadValues(JObject.Parse("""{ "a": { "$binding": "manual", "x": "@ada", "y": "@ada" } }""")), effective).ShouldBeEmpty();
    }

    [Fact]
    public void ReadValues_OfAnEffectiveDocumentThatBreaksTheRules_ReadsEveryValue()
    {
        var values = ConfigurationMasks.ReadValues(JObject.Parse("""{ "a:b": 1, "A": { "$binding": "@x" }, "a": "y" }"""));

        values.Select(value => value.Path).ShouldBe(["$['a:b']", "$.A['$binding']", "$.a"]);
        ConfigurationMasks.ReadValues(null).ShouldBeEmpty();
    }

    [Fact]
    public void ToString_OfAPlan_NamesNoValue()
    {
        var plan = ConfigurationMasks.Plan(ConfigurationMasks.ReadValues(Resolved), null, MaskMode.All);

        plan.ToString().ShouldBe("5 masked, 0 too short, 5 masks");
    }
}
