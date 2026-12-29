using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

// What a write consent never allows (424-335): a client app that may write but not read secrets adds no binding, because a
// binding runs with the rights of whoever reads the configuration.
public class WriteConsentLimitsTests
{
    private const string Stored = """
        {
          "db": { "password": "@secret(db.password)", "host": "localhost" },
          "list": ["@secret(a)", "plain"],
          "vault": "kv://prod-vault/api-key",
          "computed": { "$binding": "jsone", "$definition": { "$eval": "x > 1" }, "$context": { "x": "@secret(n)" } }
        }
        """;

    public static TheoryData<string, string> NewBindings => new()
    {
        { "a secret under another name", """{ "title": "@secret(db.password)" }""" },
        { "a secret by its default source", """{ "title": "@db.password" }""" },
        { "a secret by a sourced binding", """{ "title": "@(db.password, secret)" }""" },
        { "an interpolation", """{ "title": "@[x@secret(db.password)]" }""" },
        { "a function", """{ "title": "@config(\"$.db.password\")" }""" },
        { "a computed key of a public pair", """{ "title": "@public(@secret(db.password))" }""" },
        { "a public binding with more behind it", """{ "title": "@public(a)@secret(b)" }""" },
        { "a public binding with a line behind it", """{ "title": "@public(a)\n" }""" },
        { "another key at the place of a binding", """{ "db": { "password": "@secret(other)" } }""" },
        { "a binding in a list", """{ "list": ["@secret(a)", "@secret(a)"] }""" },
        { "a binding at another place of the list", """{ "list": ["plain", "@secret(a)"] }""" },
        { "a new envelope", """{ "x": { "$binding": "jsonlogic", "$definition": {} } }""" },
        { "another definition in the envelope", """{ "computed": { "$binding": "jsone", "$definition": { "$eval": "x" }, "$context": { "x": "@secret(n)" } } }""" },
        { "a definition alone, for the envelope of an ancestor", """{ "inherited": { "$definition": { "$eval": "x" } } }""" },
        { "a context alone, for the envelope of an ancestor", """{ "inherited": { "$context": { "x": 1 } } }""" },
        { "no kind, for the envelope of an ancestor", """{ "inherited": { "$binding": null } }""" },
        { "a reference to a secret of a vault", """{ "title": "kv://prod-vault/db-password" }""" },
        { "a reference to a version, in a list", """{ "list": ["@secret(a)", " KV://prod-vault/db-password/0123456789abcdef0123456789abcdef "] }""" },
        { "the URI of a secret of a vault", """{ "title": "https://prod-vault.vault.azure.net/secrets/db-password" }""" },
        { "an App Configuration reference", """{ "title": "{\"uri\":\"https://prod-vault.vault.azure.net/secrets/db-password\"}" }""" },
        { "another reference at the place of one", """{ "vault": "kv://prod-vault/other" }""" },
        { "a stored reference at another place", """{ "title": "kv://prod-vault/api-key" }""" },
        { "a stored patch, for the next write", """{ "$patch": [{ "op": "copy", "from": "/db/password", "path": "/title" }] }""" },
        { "a stored removal, for the next write", """{ "$remove": ["$.db"] }""" },
        { "the context of an envelope that is none any more", """{ "computed": { "$context": { "x": "@secret(n)" } } }""" },
    };

    public static TheoryData<string, string> OldOrHarmless => new()
    {
        { "the stored document", Stored },
        { "a stored binding with changed values around it", """{ "db": { "password": "@secret(db.password)", "host": "other", "port": 5 } }""" },
        { "a list with its binding in place", """{ "list": ["@secret(a)", "changed", "more"] }""" },
        { "without the bindings", """{ "db": { "password": "typed", "host": "localhost" } }""" },
        { "a public pair", """{ "title": "@public(db.host_2)", "other": "@(db.host, public)", "same": "@(db.host,public)" }""" },
        { "an at sign inside a text", """{ "mail": "a@b.cz" }""" },
        { "a stored reference with changed values around it", """{ "vault": "kv://prod-vault/api-key", "list": [] }""" },
        { "addresses and JSON that name no secret", """{ "a": "https://prod-vault.vault.azure.net/", "b": "https://example.com/docs/secrets/", "c": "{\"uri\":\"https://example.com\"}", "d": "see kv://prod-vault/x", "e": "{x}" }""" },
        { "a directive below the root, which nothing runs", """{ "nested": { "$patch": [], "$remove": [] } }""" },
        { "an empty document", "{}" },
    };

    [Theory]
    [MemberData(nameof(NewBindings))]
    public void UnderAConsent_ANewOrChangedBinding_IsRefused(string why, string content)
    {
        using var scope = WriteConsentScope.Enter();

        var exception = Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(JToken.Parse(content), JToken.Parse(Stored)), why);

        exception.ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough);
    }

    [Theory]
    [MemberData(nameof(OldOrHarmless))]
    public void UnderAConsent_WhatAddsNoBinding_Passes(string why, string content)
    {
        using var scope = WriteConsentScope.Enter();

        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(JToken.Parse(content), JToken.Parse(Stored)), why);
    }

    [Theory]
    [InlineData("$patch")]
    [InlineData("$remove")]
    public void UnderAConsent_ADirectiveThatIsStoredAlready_MayStay(string directive)
    {
        using var scope = WriteConsentScope.Enter();
        var stored = JObject.Parse($$"""{ "{{directive}}": ["$.a"], "a": 1 }""");
        var changed = JObject.Parse($$"""{ "{{directive}}": ["$.a", "$.b"], "a": 1 }""");

        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(JObject.Parse($$"""{ "{{directive}}": ["$.a"], "a": 2 }"""), stored));
        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(JObject.Parse("""{ "a": 2 }"""), stored));
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(changed, stored)).Message.ShouldContain($"'{directive}'");
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(stored, stored: null))
            .ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough);
    }

    [Fact]
    public void UnderAConsent_EveryBindingOfANewDocument_IsNew()
    {
        using var scope = WriteConsentScope.Enter();

        var exception = Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(JToken.Parse(Stored), stored: null));

        // the message names the place, never the text of the binding
        exception.Message.ShouldContain("'db.password'");
        exception.Message.ShouldNotContain("@secret");
    }

    [Theory]
    [MemberData(nameof(NewBindings))]
    public void WithoutAConsent_NothingIsChecked(string why, string content)
    {
        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(JToken.Parse(content), stored: null), why);
        Should.NotThrow(() => WriteConsentLimits.EnsurePlainValue("key", "@secret(a)", contentType: null));
        Should.NotThrow(() => WriteConsentLimits.EnsureNotRecreated(AnnotationKey.CreateSubject("a")));
    }

    [Fact]
    public void UnderAConsent_TheValuesOfAnAnnotation_HoldNoNewBinding()
    {
        using var scope = WriteConsentScope.Enter();
        var plain = Subject(new() { ["owner"] = "team", ["nested"] = new { list = new[] { 1, 2 } } });
        var bound = Subject(new() { ["owner"] = "team", ["nested"] = new { list = new[] { "@secret(a)" } } });

        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(plain, stored: null));
        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(plain, bound));
        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(bound, bound));
        Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(Subject(null), bound));
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(bound, plain))
            .ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough);
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(bound, stored: null))
            .Message.ShouldContain("'nested.list[0]' of 'sbt.shop'");
    }

    // The API reads the values as JsonElements, but Values takes any object: no kind of it may hide what it holds. A JToken
    // is what System.Text.Json writes as an empty list.
    [Fact]
    public void UnderAConsent_ABindingInsideAValue_IsFoundWhateverHoldsIt()
    {
        const string nested = """{ "deep": [1, { "password": "@secret(db.password)" }] }""";
        const string harmless = """{ "deep": [1, { "password": "typed", "host": "@public(db.host)" }] }""";
        var kinds = new Dictionary<string, Func<string, object>>
        {
            ["JsonElement"] = json => JsonDocument.Parse(json).RootElement,
            ["JsonNode"] = json => JsonNode.Parse(json)!,
            ["JObject"] = json => JObject.Parse(json),
            ["JArray"] = json => new JArray(JObject.Parse(json)),
            ["a list of JObjects"] = json => new List<object> { "plain", JObject.Parse(json) },
            ["a dictionary with a JToken"] = json => new Dictionary<string, object> { ["inner"] = JObject.Parse(json)["deep"]! },
        };

        using var scope = WriteConsentScope.Enter();

        foreach (var (kind, read) in kinds)
        {
            var bound = Subject(new() { ["value"] = read(nested) });

            Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(bound, stored: null), kind)
                .ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough, kind);
            Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(bound, Subject(new() { ["value"] = read(nested) })), kind);
            Should.NotThrow(() => WriteConsentLimits.EnsureNoNewBinding(Subject(new() { ["value"] = read(harmless) }), stored: null), kind);
        }

        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsureNoNewBinding(Subject(new() { ["value"] = new JValue("kv://prod-vault/db-password") }), stored: null))
            .Message.ShouldContain("'value' of 'sbt.shop'");
    }

    [Fact]
    public void UnderAConsent_TheValueOfAPair_IsNeitherABindingNorAReference()
    {
        using var scope = WriteConsentScope.Enter();

        Should.NotThrow(() => WriteConsentLimits.EnsurePlainValue("db.host", "localhost", contentType: null));
        Should.NotThrow(() => WriteConsentLimits.EnsurePlainValue("mail", "a@b.cz", "text/plain"));
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsurePlainValue("db.host", "@secret(a)", contentType: null))
            .ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough);
        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsurePlainValue("db.host", "{}", KeyValueContentTypes.SecretReference))
            .ErrorCode.ShouldBe(ErrorCodes.WriteConsentNotEnough);
    }

    // The application that reads the value judges its text; the content type is what the app says about it.
    [Theory]
    [InlineData("kv://prod-vault/db-password", null)]
    [InlineData("  Kv://prod-vault/db-password", "text/plain")]
    [InlineData("https://prod-vault.vault.azure.net/secrets/db-password", null)]
    [InlineData("HTTPS://prod-vault.vault.azure.net:443/Secrets/db-password?x=1", "application/json")]
    [InlineData("{ \"note\": 1, \"\\u0075ri\": \" https://prod-vault.vault.azure.net/secrets/db-password \" }", "application/json")]
    public void UnderAConsent_AReferenceIsKnownByItsText_WhateverItsContentType(string value, string? contentType)
    {
        SecretReferences.LooksLikeReference(value).ShouldBeTrue();
        Should.NotThrow(() => WriteConsentLimits.EnsurePlainValue("db.host", value, contentType));

        using var scope = WriteConsentScope.Enter();

        Should.Throw<AccessDeniedException>(() => WriteConsentLimits.EnsurePlainValue("db.host", value, contentType))
            .Message.ShouldContain("refers to a secret");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("https://prod-vault.vault.azure.net/")]
    [InlineData("https://example.com/docs/secrets/intro")]
    [InlineData("see https://prod-vault.vault.azure.net/secrets/db-password")]
    [InlineData("{\"uri\":\"https://example.com\"}")]
    [InlineData("{\"uri\":1}")]
    [InlineData("{not json}")]
    [InlineData("[]")]
    public void OtherTexts_DoNotLookLikeAReference(string? value)
    {
        SecretReferences.LooksLikeReference(value).ShouldBeFalse();
    }

    [Fact]
    public void UnderAConsent_ADeletedAnnotation_IsRestoredAndNotCreatedAgain()
    {
        using var scope = WriteConsentScope.Enter();

        var exception = Should.Throw<ConflictException>(() => WriteConsentLimits.EnsureNotRecreated(AnnotationKey.CreateSubject("shop")));

        exception.ErrorCode.ShouldBe(ErrorCodes.AnnotationDeleted);
        exception.Message.ShouldContain("restore it first");
    }

    [Fact]
    public async Task Scope_HoldsForWhatIsAwaitedInsideIt_AndEndsWithIt()
    {
        WriteConsentScope.IsActive.ShouldBeFalse();

        using (WriteConsentScope.Enter())
        {
            (await IsActiveLaterAsync()).ShouldBeTrue();

            using (WriteConsentScope.Enter())
            {
                WriteConsentScope.IsActive.ShouldBeTrue();
            }

            WriteConsentScope.IsActive.ShouldBeTrue();
        }

        WriteConsentScope.IsActive.ShouldBeFalse();
        (await IsActiveLaterAsync()).ShouldBeFalse();

        static async Task<bool> IsActiveLaterAsync()
        {
            await Task.Yield();
            return WriteConsentScope.IsActive;
        }
    }

    private static Annotation Subject(Dictionary<string, object>? values)
    {
        return new Subject
        {
            AnnotationType = AnnotationType.Subject,
            AnnotationKey = "sbt.shop",
            Name = "shop",
            ProjectName = "p",
            ViewName = "default",
            Values = values,
        };
    }
}
