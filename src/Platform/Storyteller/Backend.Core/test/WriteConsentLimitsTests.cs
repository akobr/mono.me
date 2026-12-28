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
