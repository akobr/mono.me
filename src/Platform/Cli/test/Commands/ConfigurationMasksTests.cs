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

    // @config reads the document before any binding is evaluated, so it copies the expression of a bound value: as it is,
    // with a section, into a longer text, and there as a part of JSON.
    [Theory]
    [InlineData("""{ "copy": "@config(\"/db/password\")" }""", """{ "copy": "@db.password" }""", "$.copy")]
    [InlineData("""{ "copy": "@config( \"$.db.password\" )" }""", """{ "copy": "@db.password" }""", "$.copy")]
    [InlineData("""{ "copy": "@[postgres://app:@config(\"/db/password\")\\@sql/x]" }""", """{ "copy": "postgres://app:@db.password@sql/x" }""", "$.copy")]
    [InlineData("""{ "copy": "@[@config(\"/db/password\")_old]" }""", """{ "copy": "@db.password_old" }""", "$.copy")]
    [InlineData("""{ "copy": "@config(\"/db\")" }""", """{ "copy": { "password": "@db.password", "user": "app" } }""", "$.copy.password")]
    [InlineData("""{ "copy": "@[@config(\"/db\")]" }""", """{ "copy": "{\"password\":\"@db.password\",\"tier\":\"@annotation(\\\"/tier\\\")\"}" }""", "$.copy")]
    [InlineData("""{ "tier": "@annotation(\"/tier\")", "copy": "@[@config(\"$\")]" }""", """{ "tier": "gold", "copy": "{\"tier\":\"@annotation(\\\"/tier\\\")\"}" }""", "$.copy")]
    [InlineData("""{ "hosts": ["@db.host"], "copy": "@config(\"/hosts/0\")" }""", """{ "hosts": ["sql"], "copy": "@db.host" }""", "$.copy")]
    [InlineData("""{ "first": "@config(\"/db/password\")", "copy": "@config(\"/first\")" }""", """{ "first": "@db.password", "copy": "@config(\"/db/password\")" }""", "$.first,$.copy")]
    [InlineData("""{ "which": "/db/password", "copy": "@config(@config(\"/which\"))" }""", """{ "which": "/db/password", "copy": "@db.password" }""", "$.copy")]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "url": "@[app:@config(\"/db/password\")\\@${host}]" }, "$context": { "host": "sql" } } }""", """{ "b": { "url": "app:@db.password@sql" } }""", "$.b.url")]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "'@config(\"/db/' + k + '\")'" }, "$context": { "k": "password" } } }""", """{ "b": "@db.password" }""", "$.b")]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "x": "@[@config(\"/db/password\")_old]" } } }""", """{ "b": { "x": "@db.password_old" } }""", "$.b.x")]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@[@config(\"/db/password\")_old]" } } }""", """{ "b": "@db.password_old" }""", "$.b")]
    [InlineData("""{ "refs": { "tier": "@annotation(\"/tier\")" }, "b": { "$binding": "jsone", "$definition": { "$eval": "uppercase(x)" }, "$context": { "x": "@[@config(\"/refs\")]" } } }""", """{ "refs": { "tier": "gold" }, "b": "{\"TIER\":\"@ANNOTATION(\\\"/TIER\\\")\"}" }""", "$.b")]
    [InlineData("""{ "copy": "@[postgres://app:@config(\"/db/password\")\\@sql/x]", "example": "postgres://app:@db.password@sql/x" }""", """{ "copy": "postgres://app:@db.password@sql/x", "example": "postgres://app:@db.password@sql/x" }""", "$.copy")]
    [InlineData("""{ "example": "app:@db.password@sql", "b": { "$binding": "jsone", "$definition": { "url": "app:${pw}@sql" }, "$context": { "pw": "@db.password" } } }""", """{ "example": "app:@db.password@sql", "b": { "url": "app:@db.password@sql" } }""", "$.b.url")]
    public void FindUnresolved_FindsTheExpressionThatConfigCopied(string effective, string resolved, string expected)
    {
        FindUnresolved(effective, resolved).ShouldBe(expected);
    }

    // Every binding here is resolved, and a value looks like the expression of another one.
    [Theory]
    [InlineData("""{ "mail": "ada@db.password", "copy": "@config(\"/mail\")" }""", """{ "mail": "ada@db.password", "copy": "ada@db.password" }""")]
    [InlineData("""{ "list": ["@acme", "ada@acme.com"], "copy": "@config(\"/list/1\")", "all": "@config(\"/mails\")", "mails": { "ada": "ada@acme.com" } }""", """{ "list": ["Acme Inc.", "ada@acme.com"], "copy": "ada@acme.com", "all": { "ada": "ada@acme.com" }, "mails": { "ada": "ada@acme.com" } }""")]
    [InlineData("""{ "list": ["@acme", "ada@acme.com"], "copy": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@config(\"/list/1\")", "name": "@acme" } } }""", """{ "list": ["Acme Inc.", "ada@acme.com"], "copy": "ada@acme.com" }""")]
    [InlineData("""{ "company": "@acme", "domain": "acme.com", "from": "@[noreply\\@@config(\"/domain\")]" }""", """{ "company": "Acme Inc.", "domain": "acme.com", "from": "noreply@acme.com" }""")]
    [InlineData("""{ "company": "@acme", "domains": [{ "n": "prod", "d": "acmecorp.com" }], "from": "@[noreply\\@@config(\"$.domains[?(@.n=='prod')].d\")]" }""", """{ "company": "Acme Inc.", "domains": [{ "n": "prod", "d": "acmecorp.com" }], "from": "noreply@acmecorp.com" }""")]
    [InlineData("""{ "company": "@acme", "d": { "prod": "acmecorp.com" }, "b": { "$binding": "jsone", "$definition": "@[noreply\\@@config(\"/d/${k}\")]", "$context": { "k": "prod" } } }""", """{ "company": "Acme Inc.", "d": { "prod": "acmecorp.com" }, "b": "noreply@acmecorp.com" }""")]
    [InlineData("""{ "company": "@acme", "from": "@mail.config.sender" }""", """{ "company": "Acme Inc.", "from": "noreply@acme.com" }""")]
    [InlineData("""{ "company": "@acme", "scope": "@[\\@acme]", "handle": "@npm.scope" }""", """{ "company": "Acme Inc.", "scope": "@acme", "handle": "@acme" }""")]
    [InlineData("""{ "company": "@acme", "social": "@annotation(\"/social\")" }""", """{ "company": "Acme Inc.", "social": { "handle": "@acme" } }""")]
    [InlineData("""{ "database": "@db", "host": "db.internal", "b": { "$binding": "jsone", "$definition": "app:${pw}@${host}", "$context": { "pw": "@db_password", "host": "@config(\"/host\")" } } }""", """{ "database": "main", "host": "db.internal", "b": "app:s3cr3t@db.internal" }""")]
    [InlineData("""{ "npm": { "$binding": "jsone", "$definition": { "scope": "@[\\@acme]", "token": { "$eval": "token" } }, "$context": { "token": "@acme.npm.token" } } }""", """{ "npm": { "scope": "@acme", "token": "s3cr3t" } }""")]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "name": { "$eval": "name" }, "from": "noreply@acme.com", "to": { "$eval": "to" } }, "$context": { "name": "@acme", "to": "ada@acme.com" } } }""", """{ "b": { "name": "Acme Inc.", "from": "noreply@acme.com", "to": "ada@acme.com" } }""")]
    public void FindUnresolved_OfAResolvedDocument_IsEmpty(string effective, string resolved)
    {
        FindUnresolved(effective, resolved).ShouldBeEmpty();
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
    [InlineData("""{ "$eval": "lowercase(pw)" }""", "to @db.password", true)]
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

    // The API evaluates a result that starts with @, and leaves it when nothing has that name. In a longer text, what follows
    // the expression has to be a text that the $definition writes behind a value, or it puts values together. For a key of one
    // word only such a text counts.
    [Theory]
    [InlineData("\"${pw}_db\"", "@db.password_db", true)]
    [InlineData("\"${pw}1\"", "@db.password1", true)]
    [InlineData("\"${pw}${user}\"", "@db.passwordapp", true)]
    [InlineData("\"https://${pw}prod.example.com/${user}\"", "https://@db.passwordprod.example.com/app", true)]
    [InlineData("""{ "$eval": "'to ' + pw + '_db'" }""", "to @db.password_db", true)]
    [InlineData("""{ "$eval": "uppercase('to ' + pw + '_db')" }""", "TO @DB.PASSWORD_DB", true)]
    [InlineData("""{ "cat": ["to ", { "var": "pw" }, "_db"] }""", "to @db.password_db", true)]
    [InlineData("\"to ${company}_db\"", "to @acme_db", true)]
    [InlineData("\"to ${pw}${user}\"", "to @db.passwordapp", true)]
    [InlineData("""{ "$eval": "'to ' + pw + user" }""", "to @db.passwordapp", true)]
    [InlineData("""{ "cat": ["to ", { "var": "pw" }, { "var": "user" }] }""", "to @db.passwordapp", true)]
    [InlineData("""{ "cat": ["to ", { "var": "pw" }, "", { "var": "user" }] }""", "to @db.passwordapp", true)]
    [InlineData("\"${c}${host}\"", "noreply@acmecorp.com", false)]
    [InlineData("""{ "cat": [{ "var": "user" }, "@", { "var": "host" }] }""", "app@db.passwords.example.com", false)]
    [InlineData("\"app@${host}\"", "app@db.passwords.example.com", false)]
    [InlineData("\"postgres://${user}:${pw}@db.passwords.example.com\"", "postgres://app:s3cr3t@db.passwords.example.com", false)]
    [InlineData("\"noreply@${host}\"", "noreply@acmecorp.com", false)]
    [InlineData("""{ "$eval": "handle" }""", "@acmecorp", false)]
    [InlineData("""{ "cat": [{ "var": "c" }, "@", { "var": "host" }] }""", "noreply@acmecorp.com", false)]
    public void FindUnresolved_BelowAnObjectBinding_FindsAnExpressionThatGotLonger(string definition, string value, bool expected)
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(new JObject
        {
            ["value"] = new JObject
            {
                ["$binding"] = "jsone",
                ["$definition"] = JToken.Parse(definition),
                ["$context"] = new JObject { ["user"] = "app", ["pw"] = "@db.password", ["company"] = "@acme", ["host"] = "@mail.host", ["handle"] = "@npm.scope", ["c"] = "noreply" },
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
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$$binding": "jsone", "$$definition": { "$$eval": "x" }, "$$context": { "x": "@db.password" } } } }""", true)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$$binding": "jsone", "$$definition": { "$$eval": "x" }, "$$context": { "x": "a@b.c" } } } }""", false)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@annotation(\"/tier\")", "y": "@annotation( \"$.tier\" , \"Subject\" )" } } }""", false)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@annotation(@db.path)" } } }""", true)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@[@annotation(\"/tier\"):@db.password]" } } }""", true)]
    [InlineData("""{ "host": "sql", "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@config(\"/host\")" } } }""", false)]
    [InlineData("""{ "db": { "password": "@db.password" }, "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@config(\"/db\")" } } }""", true)]
    [InlineData("""{ "db": { "password": "@db.password" }, "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@config(\"/missing\")" } } }""", true)]
    [InlineData("""{ "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": { "$binding": "jsone", "$definition": { "$eval": "y" }, "$context": { "y": "@annotation(\"/tier\")" } } } } }""", true)]
    public void HasObjectBindingThatMayNeedSecrets_IsAboutWhatTheEngineGetsOrWrites(string content, bool expected)
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(JObject.Parse(content)));

        ConfigurationMasks.HasObjectBindingThatMayNeedSecrets([], effective).ShouldBe(expected);
    }

    // What an annotation or a copied text holds is not in the document, or not as an expression, but in the result.
    [Theory]
    [InlineData("@annotation(\\\"/ref\\\")", """{ "b": "gold", "mail": "ada@acme.com" }""", false)]
    [InlineData("@annotation(\\\"/ref\\\")", """{ "b": "@db.password" }""", true)]
    [InlineData("@annotation(\\\"/ref\\\")", """{ "b": { "url": "app:@db.password@sql" } }""", true)]
    [InlineData("@config(\\\"/t\\\")", """{ "t": "pw=@db.password", "b": "@db.password" }""", true)]
    [InlineData("gold", """{ "b": "ada@acme.com" }""", false)]
    public void HasObjectBindingThatMayNeedSecrets_IsAboutTheResultOfAField(string given, string resolved, bool expected)
    {
        var effective = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(JObject.Parse($$"""{ "t": "pw=@db.password", "b": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "{{given}}" } } }""")));

        ConfigurationMasks.HasObjectBindingThatMayNeedSecrets(ConfigurationMasks.ReadValues(JObject.Parse(resolved)), effective).ShouldBe(expected);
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

    // db with a bound password that has a value, next to the given values; the paths of what was found.
    private static string FindUnresolved(string effective, string resolved)
    {
        var stored = JObject.Parse(effective);
        var values = JObject.Parse(resolved);
        stored["db"] = new JObject { ["password"] = "@db.password", ["tier"] = "@annotation(\"/tier\")" };
        values["db"] = new JObject { ["password"] = "s3cr3t", ["tier"] = "gold" };

        return string.Join(',', ConfigurationMasks
            .FindUnresolved(ConfigurationMasks.ReadValues(values), ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(stored)))
            .Select(value => value.Path));
    }
}
