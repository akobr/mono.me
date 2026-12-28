using System.Reflection;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.ConditionalReads;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Binding.Language;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// ETag and If-None-Match on the effective and resolved configuration reads; ConfigurationCompositionHttpTests has the
// composition read's. ConfigurationFormatReadTests shares the internal fixture for ?format=.
public class ConfigurationConditionalReadTests
{
    internal const string Org = "acme";
    internal const string Project = "billing";
    internal const string View = "default";
    internal const string Key = "unt.invoicing.sender";

    // The item key of the ASP.NET Core integration, where FunctionContext.GetHttpContext() looks.
    private const string HttpContextItem = "HttpRequestContext";

    private static readonly FullKey FullKeyOfTheRead = FullKey.Create(AnnotationKey.Parse(Key), Org, Project, View);

    [Fact]
    public async Task GetConfiguration_CarriesAWeakTagAndAsksToRevalidate()
    {
        var (http, _) = Create(() => Stored());
        var request = Read();

        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Configuration>().Version.ShouldBe(3UL);
        var headers = Headers(request);
        headers.ETag.ToString().ShouldMatch("^W/\"e\\.[A-Za-z0-9_-]{22}\"$");
        headers.CacheControl.ToString().ShouldBe("private, no-cache");
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{1}")]
    [InlineData("\"other\", {0}")]
    [InlineData("W/\"other\" , {1}")]
    [InlineData("*")]
    public async Task GetConfiguration_IfNoneMatchListsTheTag_IsNotModified(string format)
    {
        var (http, _) = Create(() => Stored());
        var tag = await TagOfAsync(http);
        var request = Read(string.Format(format, tag, tag.Replace("W/", string.Empty, StringComparison.Ordinal)));

        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(request).ETag.ToString().ShouldBe(tag);
        Headers(request).CacheControl.ToString().ShouldBe("private, no-cache");
    }

    [Fact]
    public async Task GetConfiguration_TheTagOnAnotherHeaderLine_IsNotModified()
    {
        var (http, _) = Create(() => Stored());
        var tag = await TagOfAsync(http);
        var request = Read();
        request.Headers.TryAddWithoutValidation(HeaderNames.IfNoneMatch, ["W/\"e.other\"", tag]);

        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
    }

    [Theory]
    [InlineData("W/\"e.other\"")]
    [InlineData("junk {0}")]
    [InlineData("{0} junk")]
    [InlineData("unquoted")]
    [InlineData("")]
    public async Task GetConfiguration_AnotherOrAnInvalidIfNoneMatch_IsOk(string format)
    {
        var (http, _) = Create(() => Stored());
        var tag = await TagOfAsync(http);
        var request = Read();
        request.Headers.TryAddWithoutValidation(HeaderNames.IfNoneMatch, string.Format(format, tag));

        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        Headers(request).ETag.ToString().ShouldBe(tag);
    }

    [Fact]
    public async Task GetConfiguration_AChangedBody_GetsAnotherTag()
    {
        var stored = Stored();
        var (http, _) = Create(() => stored);
        var first = await TagOfAsync(http);

        stored = Stored(version: 4);
        var request = Read(first);
        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        Headers(request).ETag.ToString().ShouldNotBe(first);
    }

    [Fact]
    public async Task GetConfiguration_Missing_IsNotFoundWithoutATag()
    {
        var (http, _) = Create(() => null);
        var request = Read("*");

        var result = await http.GetConfiguration(request, Org, Project, View, Key);

        result.ShouldBeOfType<NotFoundResult>();
        Headers(request).ContainsKey(HeaderNames.ETag).ShouldBeFalse();
        Headers(request).ContainsKey(HeaderNames.CacheControl).ShouldBeFalse();
    }

    [Fact]
    public async Task GetConfigurationResolved_WithoutBindings_IsAnsweredWithoutTheResolver()
    {
        var (http, configurations) = Create(() => Stored());
        var effectiveTag = await TagOfAsync(http);
        configurations.Calls.Clear();
        var request = Machine(mtls: true);

        var result = await http.GetConfigurationResolved(request, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Configuration>().Content["sender"]!.Value<string>().ShouldBe("billing@example.com");
        configurations.Calls.ShouldBe([nameof(IConfigurationService.GetRawConfigurationAsync), nameof(IConfigurationService.HasBindings)]);
        var tag = Headers(request).ETag.ToString();
        tag.ShouldStartWith("W/\"r.");
        tag.ShouldNotBe(effectiveTag);
    }

    [Fact]
    public async Task GetConfigurationResolved_WithoutBindings_TheSameTag_IsNotModifiedWithTheSameHeaders()
    {
        var (http, configurations) = Create(() => Stored());
        var first = Machine(mtls: true);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();
        var second = Machine(mtls: true, ifNoneMatch: tag);

        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(second).ETag.ToString().ShouldBe(tag);
        Headers(second).CacheControl.ToString().ShouldBe("no-store");
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.ResolveConfigurationAsync));
    }

    // The project changed its choice from machines with a certificate to federated ones: the reason changes, so the tag of
    // the old one is no 304, and the new one repeats its own reason (424-480).
    [Fact]
    public async Task GetConfigurationResolved_WithheldSecrets_AfterAnotherChoice_AreNotAnsweredWithTheOldReason()
    {
        var (certificates, _) = Create(() => Stored());
        var (federated, _) = Create(() => Stored(), policies: FixedKeyValuePolicies.For(SecretDeliveryKind.Federated));
        var first = Machine(mtls: false);
        await certificates.GetConfigurationResolved(first, Org, Project, View, Key);
        var second = Machine(mtls: false, ifNoneMatch: Headers(first).ETag.ToString());

        var afterTheChange = await federated.GetConfigurationResolved(second, Org, Project, View, Key);
        var third = Machine(mtls: false, ifNoneMatch: Headers(second).ETag.ToString());
        var repeated = await federated.GetConfigurationResolved(third, Org, Project, View, Key);

        afterTheChange.ShouldBeOfType<OkObjectResult>();
        Headers(first)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByMtls);
        Headers(second)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByFederation);
        repeated.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(third)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByFederation);
    }

    [Fact]
    public async Task GetConfigurationResolved_WithheldSecrets_RepeatTheWithheldHeaderOnTheNotModified()
    {
        var (http, _) = Create(() => Stored());
        var first = Machine(mtls: false);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();
        var second = Machine(mtls: false, ifNoneMatch: tag);

        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(second)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByMtls);
        Headers(second).CacheControl.ToString().ShouldBe("private, no-cache");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetConfigurationResolved_SecretsReadAndWithheld_NeverShareATag(bool bound)
    {
        var (http, _) = Create(() => Stored(), bound ? Resolve("db-1") : null);
        var reading = Machine(mtls: true);
        var withheld = Machine(mtls: false);

        await http.GetConfigurationResolved(reading, Org, Project, View, Key);
        var result = await http.GetConfigurationResolved(Machine(mtls: false, ifNoneMatch: Headers(reading).ETag.ToString()), Org, Project, View, Key);
        await http.GetConfigurationResolved(withheld, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        Headers(withheld).ETag.ToString().ShouldNotBe(Headers(reading).ETag.ToString());
    }

    [Fact]
    public async Task GetConfigurationResolved_WithBindings_ResolvesWithTheSecretRightsOfTheCaller()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));

        await http.GetConfigurationResolved(Machine(mtls: true), Org, Project, View, Key);
        await http.GetConfigurationResolved(Machine(mtls: false), Org, Project, View, Key);

        configurations.IncludeSecrets.ShouldBe([true, false]);
    }

    [Fact]
    public async Task GetConfigurationResolved_NoSecretRights_IsPrivateWithoutTheWithheldHeader()
    {
        // a machine without Secrets.Read has no secret rights in every build
        var (http, _) = Create(() => Stored(), Resolve("db-1"));
        var reading = Machine(mtls: true);
        var neither = WithHttpContext(KeyValueRequests.Machine(mtls: false, roles: [Scopes.Configuration.Read]), ifNoneMatch: null);

        await http.GetConfigurationResolved(reading, Org, Project, View, Key);
        var result = await http.GetConfigurationResolved(neither, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        Headers(neither).CacheControl.ToString().ShouldBe("private, no-cache");
        Headers(neither).ContainsKey(SecretRights.WithheldHeader).ShouldBeFalse();
        Headers(neither).ETag.ToString().ShouldNotBe(Headers(reading).ETag.ToString());
    }

    // A read reports only the read right withheld: mTLS would not let a machine with Secrets.Write alone read secrets,
    // so it gets no withheld header and the tag of a machine without the secrets scopes.
    [Fact]
    public async Task GetConfigurationResolved_OnlyTheWriteRightWithheld_IsPrivateWithoutTheWithheldHeader()
    {
        var (http, _) = Create(() => Stored());
        var writing = WithHttpContext(KeyValueRequests.Machine(mtls: false, roles: [Scopes.Configuration.Read, Scopes.Secrets.Write]), ifNoneMatch: null);
        var neither = WithHttpContext(KeyValueRequests.Machine(mtls: false, roles: [Scopes.Configuration.Read]), ifNoneMatch: null);
        var withheld = Machine(mtls: false);

        await http.GetConfigurationResolved(writing, Org, Project, View, Key);
        await http.GetConfigurationResolved(neither, Org, Project, View, Key);
        await http.GetConfigurationResolved(withheld, Org, Project, View, Key);

        Headers(writing).ContainsKey(SecretRights.WithheldHeader).ShouldBeFalse();
        Headers(writing).CacheControl.ToString().ShouldBe("private, no-cache");
        Headers(writing).ETag.ToString().ShouldBe(Headers(neither).ETag.ToString());
        Headers(withheld)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByMtls);
        Headers(withheld).ETag.ToString().ShouldNotBe(Headers(writing).ETag.ToString());
    }

    // A user acting through an actor under NoSecretReveal is read as a user without secret rights, in every build, and
    // learns why: the header names the actor, on the 200 and on the 304.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetConfigurationResolved_ThroughARestrictedActor_IsEvaluatedWithoutSecretsAndSaysWhy(bool bound)
    {
        var (http, configurations) = Create(() => Stored(), bound ? Resolve("db-1") : null, role: AccountRole.ContributorWithSecrets);
        using var provider = Manifests();
        var first = Delegated(provider: provider);
        var result = await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var second = Delegated(ifNoneMatch: Headers(first).ETag.ToString(), provider: provider);

        var notModified = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        notModified.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        configurations.IncludeSecrets.Count.ShouldBe(bound ? 1 : 0);
        configurations.IncludeSecrets.ShouldAllBe(includeSecrets => !includeSecrets);

        foreach (var request in new[] { first, second })
        {
            Headers(request)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByActor);
            Headers(request).CacheControl.ToString().ShouldBe("private, no-cache");
        }
    }

    // The actor's variant has the body of a read without secret rights but its own header value, so it shares a tag with
    // none of the others: the same user reading directly, a machine withheld by the mTLS rule, a caller without rights.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetConfigurationResolved_ThroughARestrictedActor_NeverSharesATag(bool bound)
    {
        var (http, _) = Create(() => Stored(), bound ? Resolve("db-1") : null, role: AccountRole.ContributorWithSecrets);
        var restricted = Delegated();
        var direct = WithHttpContext(KeyValueRequests.User(), ifNoneMatch: null);
        var withheldByMtls = Machine(mtls: false);
        var neither = WithHttpContext(KeyValueRequests.Machine(mtls: false, roles: [Scopes.Configuration.Read]), ifNoneMatch: null);

        await http.GetConfigurationResolved(restricted, Org, Project, View, Key);
        await http.GetConfigurationResolved(direct, Org, Project, View, Key);
        await http.GetConfigurationResolved(withheldByMtls, Org, Project, View, Key);
        await http.GetConfigurationResolved(neither, Org, Project, View, Key);
        var replayed = await http.GetConfigurationResolved(Delegated(ifNoneMatch: Headers(direct).ETag.ToString()), Org, Project, View, Key);

        new[] { restricted, direct, withheldByMtls, neither }.Select(request => Headers(request).ETag.ToString()).Distinct().Count().ShouldBe(4);
        replayed.ShouldBeOfType<OkObjectResult>("the tag of the direct read names the variant with secrets");
        Headers(direct).ContainsKey(SecretRights.WithheldHeader).ShouldBeFalse();
        Headers(withheldByMtls)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByMtls);
        Headers(restricted)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByActor);
    }

    // A user whose sign-in is not recent (Auth:StepUp) is read without secrets and learns why, on the 200 and the 304; the
    // tag is its own, so after a new sign-in the old tag never answers 304 (424-264).
    [Fact]
    public async Task GetConfigurationResolved_WithAStaleSignIn_IsEvaluatedWithoutSecretsAndSaysWhy()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"), role: AccountRole.ContributorWithSecrets);
        using var provider = Manifests();
        var first = WithHttpContext(KeyValueRequests.User().WithSignIn(TestRequests.StaleSignIn), ifNoneMatch: null, provider);
        var result = await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var second = WithHttpContext(KeyValueRequests.User().WithSignIn(TestRequests.StaleSignIn), Headers(first).ETag.ToString(), provider);
        var notModified = await http.GetConfigurationResolved(second, Org, Project, View, Key);
        var fresh = WithHttpContext(KeyValueRequests.User(), Headers(first).ETag.ToString(), provider);
        var afterSignIn = await http.GetConfigurationResolved(fresh, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        notModified.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        afterSignIn.ShouldBeOfType<OkObjectResult>("the stale variant's tag never matches the read with secrets");
        configurations.IncludeSecrets.ShouldBe([false, true]);

        foreach (var request in new[] { first, second })
        {
            Headers(request)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByStepUp);
            Headers(request).CacheControl.ToString().ShouldBe("private, no-cache");
        }

        Headers(fresh).ContainsKey(SecretRights.WithheldHeader).ShouldBeFalse();
    }

    // The actor wins: a new sign-in would not lift NoSecretReveal, so a stale delegated user learns about the actor.
    [Fact]
    public async Task GetConfigurationResolved_ThroughARestrictedActorWithAStaleSignIn_NamesTheActor()
    {
        var (http, _) = Create(() => Stored(), Resolve("db-1"), role: AccountRole.ContributorWithSecrets);
        var request = WithHttpContext(TestRequests.DelegatedUser().WithSignIn(TestRequests.StaleSignIn), ifNoneMatch: null);

        await http.GetConfigurationResolved(request, Org, Project, View, Key);

        Headers(request)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByActor);
    }

    // An actor that allows secrets leaves the user the read right: the read is the one with secrets, without the header.
    [Fact]
    public async Task GetConfigurationResolved_ThroughAnActorThatAllowsSecrets_ReadsTheSecrets()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"), role: AccountRole.ContributorWithSecrets);
        var request = Delegated(restrictions: []);

        await http.GetConfigurationResolved(request, Org, Project, View, Key);

        configurations.IncludeSecrets.ShouldBe([true]);
        Headers(request).ContainsKey(SecretRights.WithheldHeader).ShouldBeFalse();
        Headers(request).CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    public async Task GetConfigurationResolved_RecordedInputs_TagTheReadByTheirMarkers()
    {
        // without the manifests of the process every read resolves, and the tag still follows the inputs
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        var first = Machine(mtls: true);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        var unchanged = Machine(mtls: true, ifNoneMatch: tag);
        var unchangedResult = await http.GetConfigurationResolved(unchanged, Org, Project, View, Key);
        configurations.Marker = "\"2\"";
        var changed = Machine(mtls: true, ifNoneMatch: tag);
        var changedResult = await http.GetConfigurationResolved(changed, Org, Project, View, Key);

        tag.ShouldStartWith("W/\"d.");
        unchangedResult.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        changedResult.ShouldBeOfType<OkObjectResult>();
        Headers(changed).ETag.ToString().ShouldNotBe(tag);
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(3);
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.AreDependenciesUnchangedAsync));
    }

    [Fact]
    public async Task GetConfigurationResolved_VolatileInputs_TagTheResolvedBody()
    {
        var value = "db-1";
        var (http, configurations) = Create(
            () => Stored(),
            (configuration, _) =>
            {
                configuration.Content["host"] = value;
                return configuration;
            },
            Volatile);
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        var unchanged = Machine(mtls: true, ifNoneMatch: tag, provider: provider);
        var unchangedResult = await http.GetConfigurationResolved(unchanged, Org, Project, View, Key);
        value = "db-2";
        var changed = Machine(mtls: true, ifNoneMatch: tag, provider: provider);
        var changedResult = await http.GetConfigurationResolved(changed, Org, Project, View, Key);

        tag.ShouldStartWith("W/\"b.");
        unchangedResult.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        changedResult.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Configuration>().Content["host"]!.Value<string>().ShouldBe("db-2");
        Headers(changed).ETag.ToString().ShouldNotBe(tag);
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(3, "a volatile document is resolved for every read");
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.AreDependenciesUnchangedAsync));
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.GetResolvedConfigurationAsync));
    }

    [Fact]
    public async Task GetConfigurationResolved_AServiceThatIgnoresTheCollector_TagsTheResolvedBody()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"), record: null);
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        await http.GetConfigurationResolved(Machine(mtls: true, ifNoneMatch: tag, provider: provider), Org, Project, View, Key);

        tag.ShouldStartWith("W/\"b.", customMessage: "a collector that no scope carried is volatile");
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.AreDependenciesUnchangedAsync));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetConfigurationResolved_TheTagOfAManifest_IsNotModifiedWithoutAResolve(bool strong)
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();
        configurations.Calls.Clear();
        var second = Machine(mtls: true, ifNoneMatch: strong ? tag.Replace("W/", string.Empty, StringComparison.Ordinal) : tag, provider: provider);

        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(second).ETag.ToString().ShouldBe(tag, "the 304 repeats the weak tag of the 200");
        Headers(second).CacheControl.ToString().ShouldBe("no-store");
        configurations.Calls.ShouldBe(
        [
            nameof(IConfigurationService.GetRawConfigurationAsync),
            nameof(IConfigurationService.HasBindings),
            nameof(IConfigurationService.AreDependenciesUnchangedAsync),
        ]);
        configurations.Revalidated.ShouldHaveSingleItem().ShouldHaveSingleItem().Marker.ShouldBe("\"1\"");
    }

    // The deployment turned a secret level off (424-458): the tag of a document that may have used it must not answer 304 any
    // more, since the client would go on with a secret that no read gives out. A caller without the secrets keeps its tag.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GetConfigurationResolved_ALevelTurnedOffMeanwhile_DropsTheTagOfTheCallersWithSecrets(bool readsSecrets, bool isNotModified)
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        var availability = new SwitchableAvailability();
        await using var provider = new ServiceCollection().WithNoDeletions()
            .AddConditionalReads(new ConfigurationBuilder().Build())
            .AddSingleton<IDeploymentAvailability>(availability)
            .BuildServiceProvider();
        var first = Machine(mtls: readsSecrets, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        availability.TurnOff(KeyValueProtection.Byok);
        var second = Machine(mtls: readsSecrets, ifNoneMatch: tag, provider: provider);
        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        if (isNotModified)
        {
            result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        }
        else
        {
            result.ShouldBeOfType<OkObjectResult>();
            configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2);
            Headers(second).ETag.ToString().ShouldNotBe(tag);
        }

        // Back on, the first tag is the current one again.
        availability.TurnEverythingOn();
        var third = Machine(mtls: readsSecrets, ifNoneMatch: tag, provider: provider);
        (await http.GetConfigurationResolved(third, Org, Project, View, Key)).ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
    }

    // The level is on only while the document resolves: its tag says that it is off, so once it is off again the tag must
    // not answer 304 for a body that no read gives out.
    [Fact]
    public async Task GetConfigurationResolved_ALevelThatChangesDuringTheResolve_LeavesNoManifest()
    {
        var availability = new SwitchableAvailability();
        availability.TurnOff(KeyValueProtection.Byok);
        var resolve = Resolve("db-1");
        var (http, configurations) = Create(
            () => Stored(),
            (configuration, readsSecrets) =>
            {
                availability.TurnEverythingOn();
                return resolve(configuration, readsSecrets);
            });
        await using var provider = new ServiceCollection().WithNoDeletions()
            .AddConditionalReads(new ConfigurationBuilder().Build())
            .AddSingleton<IDeploymentAvailability>(availability)
            .BuildServiceProvider();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);

        availability.TurnOff(KeyValueProtection.Byok);
        await http.GetConfigurationResolved(Machine(mtls: true, ifNoneMatch: Headers(first).ETag.ToString(), provider: provider), Org, Project, View, Key);

        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2, "it is resolved again, which refuses the level");
    }

    [Fact]
    public async Task GetConfigurationResolved_TheTagOfAManifest_RepeatsTheWithheldHeader()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: false, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var second = Machine(mtls: false, ifNoneMatch: Headers(first).ETag.ToString(), provider: provider);

        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(1);
        Headers(second)[SecretRights.WithheldHeader].ToString().ShouldBe(SecretRights.WithheldByMtls);
        Headers(second).CacheControl.ToString().ShouldBe("private, no-cache");
    }

    [Fact]
    public async Task GetConfigurationResolved_AChangedInput_ResolvesAndDropsTheManifest()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        configurations.Marker = "\"2\"";
        var changed = Machine(mtls: true, ifNoneMatch: tag, provider: provider);
        var changedResult = await http.GetConfigurationResolved(changed, Org, Project, View, Key);
        var again = Machine(mtls: true, ifNoneMatch: tag, provider: provider);
        await http.GetConfigurationResolved(again, Org, Project, View, Key);

        changedResult.ShouldBeOfType<OkObjectResult>();
        Headers(changed).ETag.ToString().ShouldNotBe(tag);
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(3);
        configurations.Revalidated.Count.ShouldBe(1, "the manifest that did not revalidate is gone");
    }

    [Fact]
    public async Task GetConfigurationResolved_AManifestOfAnotherInstance_ResolvesAndStillAnswersNotModified()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var instance = Manifests();
        using var otherInstance = Manifests();
        var first = Machine(mtls: true, provider: instance);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var second = Machine(mtls: true, ifNoneMatch: Headers(first).ETag.ToString(), provider: otherInstance);

        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(second).ETag.ToString().ShouldBe(Headers(first).ETag.ToString(), "a d tag is the same on every instance");
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2);
        configurations.Revalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetConfigurationResolved_AManifestOfOtherRights_IsNotRevalidated()
    {
        // one machine on one channel whose rights changed: the secrets are withheld at first, then it may not read them
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var withheld = Machine(mtls: false, provider: provider);
        await http.GetConfigurationResolved(withheld, Org, Project, View, Key);
        var neither = WithHttpContext(
            KeyValueRequests.Machine(mtls: false, roles: [Scopes.Configuration.Read]),
            Headers(withheld).ETag.ToString(),
            provider);

        var result = await http.GetConfigurationResolved(neither, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>();
        configurations.Revalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetConfigurationResolved_AManifestOfAnotherRegistry_IsNotRevalidated()
    {
        var executor = new BindingExecutor();
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = new ServiceCollection().WithNoDeletions()
            .AddSingleton<IBindingCatalog>(executor)
            .AddConditionalReads(new ConfigurationBuilder().Build())
            .BuildServiceProvider();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);

        executor.RegisterSource("late", new PlainSource());
        var second = Machine(mtls: true, ifNoneMatch: Headers(first).ETag.ToString(), provider: provider);
        var result = await http.GetConfigurationResolved(second, Org, Project, View, Key);

        result.ShouldBeOfType<OkObjectResult>("a source registered later can bind what the manifest recorded as stored");
        configurations.Revalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetConfigurationResolved_AManifestOfAnotherCaller_IsNotRevalidated()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var other = WithHttpContext(
            TestRequests.MachineCarrying(KeyValueRequests.MachineRoles, machineId: "machine-2", mtls: true),
            Headers(first).ETag.ToString(),
            provider);

        var result = await http.GetConfigurationResolved(other, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified, "the same inputs give the same tag");
        configurations.Revalidated.ShouldBeEmpty("each caller is resolved, metered and audited for itself");
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2);
    }

    // The same user through an actor is another caller, even when the actor allows secrets and the tags are equal: its
    // binding reads are audited with Via, so a manifest the user recorded directly never answers it.
    [Fact]
    public async Task GetConfigurationResolved_AManifestOfTheSameUserCallingDirectly_IsNotRevalidated()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"), role: AccountRole.ContributorWithSecrets);
        using var provider = Manifests();
        var direct = WithHttpContext(KeyValueRequests.User(), ifNoneMatch: null, provider);
        await http.GetConfigurationResolved(direct, Org, Project, View, Key);
        var throughTheActor = Delegated(ifNoneMatch: Headers(direct).ETag.ToString(), provider: provider, restrictions: []);

        var result = await http.GetConfigurationResolved(throughTheActor, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified, "the same inputs give the same tag");
        configurations.Revalidated.ShouldBeEmpty("each caller is resolved, metered and audited for itself");
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2);
    }

    [Fact]
    public async Task GetConfigurationResolved_AManifestOfAnotherDocumentOrKey_IsNotRevalidated()
    {
        var stored = Stored();
        var (http, configurations) = Create(() => stored, Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var tag = Headers(first).ETag.ToString();

        stored = Stored(version: 4);
        var newer = await http.GetConfigurationResolved(Machine(mtls: true, ifNoneMatch: tag, provider: provider), Org, Project, View, Key);
        stored = Stored();
        var otherKey = await http.GetConfigurationResolved(Machine(mtls: true, ifNoneMatch: tag, provider: provider), Org, Project, View, "unt.invoicing.receiver");

        newer.ShouldBeOfType<OkObjectResult>();
        otherKey.ShouldBeOfType<OkObjectResult>();
        configurations.Revalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetConfigurationResolved_AnOlderTagListedFirst_DoesNotHideTheCurrentOne()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        var first = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(first, Org, Project, View, Key);
        var older = Headers(first).ETag.ToString();
        configurations.Marker = "\"2\"";
        var second = Machine(mtls: true, provider: provider);
        await http.GetConfigurationResolved(second, Org, Project, View, Key);
        var current = Headers(second).ETag.ToString();
        configurations.Calls.Clear();
        configurations.Revalidated.Clear();
        var request = Machine(mtls: true, ifNoneMatch: string.Join(", ", Enumerable.Repeat(older, 50).Append(current)), provider: provider);

        var result = await http.GetConfigurationResolved(request, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(request).ETag.ToString().ShouldBe(current);
        configurations.Revalidated.Count.ShouldBe(2, "each distinct tag is revalidated once, the older one first");
        configurations.Calls.ShouldNotContain(nameof(IConfigurationService.ResolveConfigurationAsync));
    }

    [Fact]
    public async Task GetConfigurationResolved_AnyTag_Resolves()
    {
        var (http, configurations) = Create(() => Stored(), Resolve("db-1"));
        using var provider = Manifests();
        await http.GetConfigurationResolved(Machine(mtls: true, provider: provider), Org, Project, View, Key);
        var request = Machine(mtls: true, ifNoneMatch: "*", provider: provider);

        var result = await http.GetConfigurationResolved(request, Org, Project, View, Key);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        Headers(request).ETag.ToString().ShouldStartWith("W/\"d.");
        configurations.Calls.Count(call => call == nameof(IConfigurationService.ResolveConfigurationAsync)).ShouldBe(2);
        configurations.Revalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetConfigurationResolved_TagsOverBindings_FollowTheConfiguredKey()
    {
        var (http, _) = Create(() => Stored(), Resolve("db-1"), Volatile);
        var key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(index => (byte)index).ToArray());
        var otherKey = Convert.ToBase64String(Enumerable.Range(2, 32).Select(index => (byte)index).ToArray());

        var instance = await ResolvedTagAsync(http, key);
        var otherInstance = await ResolvedTagAsync(http, key);
        var otherDeployment = await ResolvedTagAsync(http, otherKey);
        var process = await ResolvedTagAsync(http, entityTagKey: null);

        otherInstance.ShouldBe(instance);
        otherDeployment.ShouldNotBe(instance);
        process.ShouldNotBe(instance);
        (await ResolvedTagAsync(http, entityTagKey: null)).ShouldBe(process, "without a key the process keeps one");
    }

    [Fact]
    public async Task GetConfigurationResolved_ABindingThatFails_SendsNoTag()
    {
        var (http, _) = Create(() => Stored(), (_, _) => throw new BindingEvaluationException("Failed to evaluate '@db.host'."));
        var request = Machine(mtls: true, ifNoneMatch: "*");

        await Should.ThrowAsync<BindingEvaluationException>(() => http.GetConfigurationResolved(request, Org, Project, View, Key));

        Headers(request).ContainsKey(HeaderNames.ETag).ShouldBeFalse();
        Headers(request).ContainsKey(HeaderNames.CacheControl).ShouldBeFalse();
    }

    [Fact]
    public void Tags_FollowEveryFieldOfTheBodyButModified()
    {
        var rights = Rights(canReadSecrets: true, withheld: false);
        var tag = ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored()).ToString();

        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored()).ToString().ShouldBe(tag);
        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored(modified: DateTimeOffset.UnixEpoch.AddDays(1))).ToString().ShouldBe(tag);
        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored(version: 4)).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored(hash: "feedf00d")).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored(hash: null)).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForEffective(FullKeyOfTheRead, Stored(sender: "ops@example.com")).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForEffective(FullKey.Create(AnnotationKey.Parse(Key), Org, Project, "staging"), Stored()).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForEffective(FullKey.Create(AnnotationKey.Parse("unt.invoicing.receiver"), Org, Project, View), Stored()).ToString().ShouldNotBe(tag);
        ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), rights).ToString().ShouldNotBe(tag);
    }

    // Reading, withheld from a machine without a certificate, withheld from one that is not federated, withheld by the
    // actor, withheld by the step-up, and neither: each its own variant of the read.
    [Fact]
    public void Tags_SplitTheSixSecretRights()
    {
        var secret = new byte[32];
        var reading = Rights(canReadSecrets: true, withheld: false);
        var withheld = Rights(canReadSecrets: false, withheld: true);
        var withheldByFederation = Rights(canReadSecrets: false, withheld: true, deliveredTo: SecretDeliveryKind.Federated);
        var withheldByActor = Rights(canReadSecrets: false, withheld: false, withheldByActor: true);
        var withheldByStepUp = Rights(canReadSecrets: false, withheld: false) with { IsReadWithheldByStepUp = true };
        var neither = Rights(canReadSecrets: false, withheld: false);

        string[] resolved =
        [
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), reading).ToString(),
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), withheld).ToString(),
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), withheldByFederation).ToString(),
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), withheldByActor).ToString(),
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), withheldByStepUp).ToString(),
            ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), neither).ToString(),
        ];
        string[] bound =
        [
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), reading, secret).ToString(),
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), withheld, secret).ToString(),
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), withheldByFederation, secret).ToString(),
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), withheldByActor, secret).ToString(),
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), withheldByStepUp, secret).ToString(),
            ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), neither, secret).ToString(),
        ];

        resolved.Concat(bound).Distinct().Count().ShouldBe(12);
        bound.ShouldAllBe(tag => tag.StartsWith("W/\"b.", StringComparison.Ordinal));
    }

    // None turned off is the tag that every client holds already, whatever the release.
    [Fact]
    public void Tags_FollowTheLevelsThatAreTurnedOff_ForTheCallersWithSecretsOnly()
    {
        var reading = Rights(canReadSecrets: true, withheld: false);
        var neither = Rights(canReadSecrets: false, withheld: false);
        var secret = new byte[32];
        string Resolved(SecretRights rights, params KeyValueProtection[] off) => ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), rights, turnedOff: off).ToString();
        string Bound(SecretRights rights, params KeyValueProtection[] off) => ConfigurationEntityTags.ForResolvedBindings(FullKeyOfTheRead, Stored(), rights, secret, turnedOff: off).ToString();

        Resolved(reading).ShouldBe(ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), reading).ToString());
        new[] { Resolved(reading), Resolved(reading, KeyValueProtection.Byok), Resolved(reading, KeyValueProtection.Hyok), Resolved(reading, KeyValueProtection.Byok, KeyValueProtection.Hyok) }.ShouldBeUnique();
        Bound(reading, KeyValueProtection.Byok).ShouldNotBe(Bound(reading));
        Resolved(neither, KeyValueProtection.Byok).ShouldBe(Resolved(neither));
        Bound(neither, KeyValueProtection.Byok).ShouldBe(Bound(neither));
    }

    [Fact]
    public void Tags_OfDependencies_FollowTheEffectiveTagTheRuntimeAndEveryInput()
    {
        var effective = ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), Rights(canReadSecrets: true, withheld: false));
        IReadOnlyList<BindingDependency> inputs =
        [
            new(BindingDependencyKinds.Annotation, View, Key, "\"1\""),
            new(BindingDependencyKinds.KeyValue, View, "db.host", "\"2\""),
        ];
        var tag = ConfigurationEntityTags.ForDependencies(effective, "runtime", inputs);

        tag.ToString().ShouldMatch("^W/\"d\\.[A-Za-z0-9_-]{22}\"$");
        ConfigurationEntityTags.IsDependencies(tag).ShouldBeTrue();
        ConfigurationEntityTags.IsDependencies(effective).ShouldBeFalse();
        ConfigurationEntityTags.ForDependencies(effective, "runtime", [.. inputs]).ShouldBe(tag);
        ConfigurationEntityTags.ForDependencies(ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(version: 4), Rights(true, false)), "runtime", inputs).ShouldNotBe(tag);
        ConfigurationEntityTags.ForDependencies(effective, "other runtime", inputs).ShouldNotBe(tag);
        ConfigurationEntityTags.ForDependencies(effective, "runtime", [inputs[0]]).ShouldNotBe(tag);
        ConfigurationEntityTags.ForDependencies(effective, "runtime", [inputs[0], inputs[1] with { Marker = "\"3\"" }]).ShouldNotBe(tag);
        ConfigurationEntityTags.ForDependencies(effective, "runtime", [inputs[0], inputs[1] with { Key = "db.port" }]).ShouldNotBe(tag);
        ConfigurationEntityTags.ForDependencies(effective, "runtime", [inputs[0], inputs[1] with { Source = "staging" }]).ShouldNotBe(tag);
    }

    [Fact]
    public void DependencyManifests_KeepAManifestForItsLifetimeOnly()
    {
        var clock = new SteppingClock();
        using var manifests = new DependencyManifests(
            Options.Create(new ConditionalReadOptions { ManifestLifetime = TimeSpan.FromMinutes(5) }),
            catalog: null,
            clock);
        var manifest = Manifest("\"1\"");
        manifests.Set("caller", manifest);

        clock.Now += TimeSpan.FromMinutes(3);
        manifests.TryGet("caller", manifest.Tag, out var kept).ShouldBeTrue();
        kept.ShouldBe(manifest);

        clock.Now += TimeSpan.FromMinutes(3);
        manifests.TryGet("caller", manifest.Tag, out _).ShouldBeFalse("the lifetime is absolute, so the read at minute 3 did not extend it");
    }

    [Fact]
    public void DependencyManifests_AreKeptPerCallerAndFoundByTheStrongForm()
    {
        using var manifests = new DependencyManifests(Options.Create(new ConditionalReadOptions()));
        var manifest = Manifest("\"1\"");
        manifests.Set("caller", manifest);

        manifests.TryGet("other caller", manifest.Tag, out _).ShouldBeFalse();
        manifests.TryGet("caller", new EntityTagHeaderValue(manifest.Tag.Tag, isWeak: false), out _).ShouldBeTrue();

        manifests.Remove("caller", manifest.Tag);
        manifests.TryGet("caller", manifest.Tag, out _).ShouldBeFalse();
    }

    // Via goes with the kind, so the account, the channel and the actor stay apart in the key.
    [Fact]
    public void DependencyManifests_TellACallerThroughAnActorFromTheSameCallerDirectly()
    {
        var direct = new SecretRights(new KeyValueCaller(AuditActor.Account("tid:oid"), true, true), IsReadWithheldByDelivery: false, IsWriteWithheldByDelivery: false);
        var throughTheActor = direct with { Caller = direct.Caller with { Actor = direct.Caller.Actor with { Via = "mcp" } } };

        DependencyManifests.CallerOf(direct).ShouldBe("Account:tid:oid:User");
        DependencyManifests.CallerOf(throughTheActor).ShouldBe("Account.mcp:tid:oid:User");
    }

    // The client app goes after the actor as base64url, so a ':' of its URL never splits the key, one client's manifest
    // never answers another's read, and every client's binding reads are audited.
    [Fact]
    public void DependencyManifests_TellTheClientAppsOfAnActorApart()
    {
        var direct = new SecretRights(new KeyValueCaller(AuditActor.Account("tid:oid"), true, true), IsReadWithheldByDelivery: false, IsWriteWithheldByDelivery: false);
        SecretRights Through(string client) => direct with { Caller = direct.Caller with { Actor = direct.Caller.Actor with { Via = "mcp", ViaClient = client } } };

        DependencyManifests.CallerOf(Through("https://claude.ai/oauth/mcp-oauth-client-metadata"))
            .ShouldBe("Account.mcp@aHR0cHM6Ly9jbGF1ZGUuYWkvb2F1dGgvbWNwLW9hdXRoLWNsaWVudC1tZXRhZGF0YQ:tid:oid:User");
        DependencyManifests.CallerOf(Through("client_01JDQ8Z7Y4")).ShouldBe("Account.mcp@Y2xpZW50XzAxSkRROFo3WTQ:tid:oid:User");
        DependencyManifests.CallerOf(Through("a")).ShouldNotBe(DependencyManifests.CallerOf(Through("b")));
        DependencyManifests.CallerOf(Through("a")).ShouldNotBe(DependencyManifests.CallerOf(direct with { Caller = direct.Caller with { Actor = direct.Caller.Actor with { Via = "mcp" } } }));
    }

    [Fact]
    public void DependencyManifests_KeepNoManifestLargerThanTheCache()
    {
        using var manifests = new DependencyManifests(Options.Create(new ConditionalReadOptions { ManifestCacheSizeLimit = 2 }));
        var manifest = Manifest("\"1\"", "\"2\"");

        manifests.Set("caller", manifest);

        manifests.TryGet("caller", manifest.Tag, out _).ShouldBeFalse("a manifest counts one plus one per input");
    }

    [Fact]
    public void RuntimeVersion_FollowsTheRegisteredBindingsAndTheCode()
    {
        var executor = new BindingExecutor();
        using var manifests = new DependencyManifests(Options.Create(new ConditionalReadOptions()), executor);
        var before = manifests.GetRuntimeVersion();

        executor.RegisterSource("vault", new PlainSource());

        manifests.GetRuntimeVersion().ShouldNotBe(before);
        manifests.GetRuntimeVersion().ShouldContain("vault");
        manifests.GetRuntimeVersion().ShouldStartWith(BindingRuntimeVersion.Of(catalog: null));
        BindingRuntimeVersion.Of(catalog: null).ShouldContain(typeof(KeyValueBindingSource).Assembly.ManifestModule.ModuleVersionId.ToString("N"));
    }

    [Theory]
    [InlineData("ManifestLifetime", "00:00:00")]
    [InlineData("ManifestCacheSizeLimit", "0")]
    public void AddConditionalReads_ValidatesTheManifestCache(string setting, string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"ConditionalReads:{setting}"] = value })
            .Build();
        using var services = new ServiceCollection().WithNoDeletions().AddConditionalReads(configuration).BuildServiceProvider();

        var exception = Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IOptions<ConditionalReadOptions>>().Value);

        exception.Message.ShouldContain($"ConditionalReads:{setting}");
    }

    [Fact]
    public void AddConditionalReads_RegistersTheManifestsWithTheBindingCatalog()
    {
        var executor = new BindingExecutor();
        executor.RegisterSource("vault", new PlainSource());
        using var services = new ServiceCollection().WithNoDeletions()
            .AddSingleton<IBindingCatalog>(executor)
            .AddConditionalReads(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var manifests = services.GetRequiredService<DependencyManifests>();

        manifests.ShouldBeSameAs(services.GetRequiredService<DependencyManifests>());
        manifests.GetRuntimeVersion().ShouldContain("vault");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA=", true)]
    [InlineData("AQIDBAUGBwgJCgsMDQ4PEA==", false)]
    [InlineData("not base64!", false)]
    public void AddConditionalReads_ValidatesTheKey(string? key, bool valid)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConditionalReads:EntityTagKey"] = key })
            .Build();
        using var services = new ServiceCollection().WithNoDeletions().AddConditionalReads(configuration).BuildServiceProvider();

        var read = () => services.GetRequiredService<IOptions<ConditionalReadOptions>>().Value;

        if (valid)
        {
            read.ShouldNotThrow();
        }
        else
        {
            var exception = Should.Throw<OptionsValidationException>(read);
            exception.Message.ShouldContain("ConditionalReads:EntityTagKey");
            exception.Message.ShouldNotContain(key!);
        }
    }

    [Fact]
    public async Task AddConditionalReads_AnInvalidKey_StopsTheStart()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConditionalReads:EntityTagKey"] = "AQIDBAUGBwgJCgsMDQ4PEA==" })
            .Build();
        using var host = new HostBuilder().ConfigureServices(services => services.AddConditionalReads(configuration)).Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        exception.Message.ShouldContain("ConditionalReads:EntityTagKey");
    }

    // The contract of a conditional read in the document: the optional If-None-Match header, and on the 200 and the 304
    // the tag and the caching; the resolved read also says when the mTLS policy withheld the secrets. The effective and
    // resolved reads take the format before it (ConfigurationFormatReadTests).
    [Theory]
    [InlineData(Definitions.RouteIds.Configuration.GetConfiguration, false, new[] { Definitions.Parameters.Organization, Definitions.Parameters.Project, Definitions.Parameters.View, Definitions.Parameters.Key, Definitions.Parameters.Format, Definitions.Parameters.IfNoneMatch })]
    [InlineData(Definitions.RouteIds.Configuration.GetResolvedConfiguration, true, new[] { Definitions.Parameters.Organization, Definitions.Parameters.Project, Definitions.Parameters.View, Definitions.Parameters.Key, Definitions.Parameters.Format, Definitions.Parameters.IfNoneMatch })]
    [InlineData(Definitions.RouteIds.Configuration.GetConfigurationComposition, false, new[] { Definitions.Parameters.Organization, Definitions.Parameters.Project, Definitions.Parameters.View, Definitions.Parameters.Key, Definitions.Parameters.IfNoneMatch })]
    public async Task Document_ConfigurationReads_DeclareTheConditionalReadContract(string operationId, bool isResolved, string[] parameterNames)
    {
        var json = await OpenApiExportTests.RenderAsync();
        using var document = JsonDocument.Parse(json);

        var operation = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(entry => entry.Value)
            .Single(entry => entry.GetProperty("operationId").GetString() == operationId);

        // after the four path parameters and the format, so a generated client takes it last
        var parameters = operation.GetProperty("parameters").EnumerateArray().ToList();
        parameters.Select(parameter => parameter.GetProperty("name").GetString()).ShouldBe(parameterNames);
        parameters.Take(4).Select(parameter => parameter.GetProperty("in").GetString()).ShouldAllBe(location => location == "path");
        var ifNoneMatch = parameters[^1];
        ifNoneMatch.GetProperty("in").GetString().ShouldBe("header");
        (ifNoneMatch.TryGetProperty("required", out var required) && required.GetBoolean()).ShouldBeFalse();
        ifNoneMatch.GetProperty("schema").GetProperty("type").GetString().ShouldBe("string");
        ifNoneMatch.GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.IfNoneMatch);

        var responses = operation.GetProperty("responses");

        foreach (var status in new[] { "200", "304" })
        {
            var headers = responses.GetProperty(status).GetProperty("headers");
            headers.GetProperty(HeaderNames.ETag).GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.EntityTag, status);
            headers.GetProperty(HeaderNames.CacheControl).GetProperty("description").GetString().ShouldBe(
                isResolved ? Definitions.Descriptions.CacheControlResolvedRead : Definitions.Descriptions.CacheControlConfigurationRead,
                status);
            headers.TryGetProperty(SecretRights.WithheldHeader, out var withheld).ShouldBe(isResolved, status);

            if (isResolved)
            {
                withheld.GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.SecretsWithheld, status);
            }

            headers.EnumerateObject().ShouldAllBe(header => header.Value.GetProperty("schema").GetProperty("type").GetString() == "string", status);
        }

        responses.GetProperty("304").TryGetProperty("content", out _).ShouldBeFalse();
        operation.GetProperty("description").GetString()!.ShouldContain("If-None-Match");
    }

    // An attribute argument must be a constant, which HeaderNames.IfNoneMatch is not.
    [Fact]
    public void IfNoneMatchParameter_IsTheHeaderName()
    {
        Definitions.Parameters.IfNoneMatch.ShouldBe(HeaderNames.IfNoneMatch);
    }

    // A resolve that records one input, db.host in the version of ConfigurationProxy.Marker. role: the role of every user.
    internal static (ConfigurationHttp Http, ConfigurationProxy Configurations) Create(
        Func<Configuration?> stored,
        Func<Configuration, bool, Configuration>? resolve = null,
        AccountRole role = AccountRole.Reader,
        IKeyValuePolicyStore? policies = null)
    {
        return Create(stored, resolve, (proxy, dependencies) => dependencies.Record(new BindingDependency(BindingDependencyKinds.KeyValue, View, "db.host", proxy.Marker)), role, policies);
    }

    // record: what a resolve does with the collector it is given, after a scope carried it; null: it ignores the collector.
    internal static (ConfigurationHttp Http, ConfigurationProxy Configurations) Create(
        Func<Configuration?> stored,
        Func<Configuration, bool, Configuration>? resolve,
        Action<ConfigurationProxy, BindingDependencies>? record,
        AccountRole role = AccountRole.Reader,
        IKeyValuePolicyStore? policies = null)
    {
        var configurations = DispatchProxy.Create<IConfigurationService, ConfigurationProxy>();
        var proxy = (ConfigurationProxy)(object)configurations;
        proxy.Stored = stored;
        proxy.Resolve = resolve;
        proxy.Record = record;
        var http = new ConfigurationHttp(
            configurations,
            DispatchProxy.Create<IAnnotationService, NoDeletedAnnotations>(),
            new RoleAccess(role),
            policies ?? new FixedKeyValuePolicies(requireMtls: true),
            NullLogger<ConfigurationHttp>.Instance);
        return (http, proxy);
    }

    // A resolve whose inputs are volatile, like one that runs JSON-e.
    internal static void Volatile(ConfigurationProxy proxy, BindingDependencies dependencies)
    {
        dependencies.MarkVolatile("JSON-e can read the clock.");
    }

    // The services of one process with its manifests.
    internal static ServiceProvider Manifests()
    {
        return new ServiceCollection().WithNoDeletions().AddConditionalReads(new ConfigurationBuilder().Build()).BuildServiceProvider();
    }

    internal static DependencyManifest Manifest(params string[] markers)
    {
        var effective = ConfigurationEntityTags.ForResolved(FullKeyOfTheRead, Stored(), Rights(canReadSecrets: true, withheld: false));
        IReadOnlyList<BindingDependency> dependencies = markers.Select((marker, index) => new BindingDependency(BindingDependencyKinds.KeyValue, View, $"key{index}", marker)).ToList();
        return new DependencyManifest(ConfigurationEntityTags.ForDependencies(effective, "runtime", dependencies), effective, "runtime", dependencies);
    }

    internal static Func<Configuration, bool, Configuration> Resolve(string host)
    {
        return (configuration, _) =>
        {
            configuration.Content["host"] = host;
            return configuration;
        };
    }

    internal static async Task<string> TagOfAsync(ConfigurationHttp http)
    {
        var request = Read();
        await http.GetConfiguration(request, Org, Project, View, Key);
        return Headers(request).ETag.ToString();
    }

    internal static async Task<string> ResolvedTagAsync(ConfigurationHttp http, string? entityTagKey)
    {
        var request = Machine(mtls: true);
        var services = new ServiceCollection().WithNoDeletions();

        if (entityTagKey is not null)
        {
            services.AddSingleton(Options.Create(new ConditionalReadOptions { EntityTagKey = entityTagKey }));
        }

        await using var provider = services.BuildServiceProvider();
        request.FunctionContext.InstanceServices = provider;
        await http.GetConfigurationResolved(request, Org, Project, View, Key);
        return Headers(request).ETag.ToString();
    }

    // A user: the effective read needs no secret rights.
    internal static TestHttpRequestData Read(string? ifNoneMatch = null)
    {
        return WithHttpContext(KeyValueRequests.User(), ifNoneMatch);
    }

    // Secret rights come from machines, because a DEV_AUTH build skips the role check that gives users secret rights:
    // with a certificate the machine reads secrets, without one they are withheld (the project requires mTLS).
    internal static TestHttpRequestData Machine(bool mtls, string? ifNoneMatch = null, IServiceProvider? provider = null)
    {
        return WithHttpContext(KeyValueRequests.Machine(mtls), ifNoneMatch, provider);
    }

    // A user acting through the actor of TestRequests.DelegatedUser, NoSecretReveal unless restrictions are given. The
    // restriction holds in every build, so the actor withholds the secrets from a Debug (DEV_AUTH) user too.
    private static TestHttpRequestData Delegated(string? ifNoneMatch = null, IServiceProvider? provider = null, IReadOnlyList<string>? restrictions = null)
    {
        return WithHttpContext(TestRequests.DelegatedUser(restrictions), ifNoneMatch, provider);
    }

    // provider: the services of the process, e.g. its manifests; the request keeps an empty provider without it.
    internal static TestHttpRequestData WithHttpContext(TestHttpRequestData request, string? ifNoneMatch, IServiceProvider? provider = null)
    {
        request.FunctionContext.Items[HttpContextItem] = new DefaultHttpContext();

        if (provider is not null)
        {
            request.FunctionContext.InstanceServices = provider;
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation(HeaderNames.IfNoneMatch, ifNoneMatch);
        }

        return request;
    }

    internal static IHeaderDictionary Headers(TestHttpRequestData request)
    {
        return ((HttpContext)request.FunctionContext.Items[HttpContextItem]).Response.Headers;
    }

    // withheld: from a machine, because the project gives its secrets to others, by default to those with a certificate;
    // withheldByActor: by an actor under NoSecretReveal, which leaves the write right.
    internal static SecretRights Rights(bool canReadSecrets, bool withheld, bool withheldByActor = false, SecretDeliveryKind deliveredTo = SecretDeliveryKind.Certificate)
    {
        var caller = new KeyValueCaller(AuditActor.System, canReadSecrets, canReadSecrets || withheldByActor);
        return new SecretRights(caller, IsReadWithheldByDelivery: withheld, IsWriteWithheldByDelivery: withheld)
        {
            DeliveryKinds = withheld ? [deliveredTo] : [],
            IsReadWithheldByActor = withheldByActor,
        };
    }

    internal static Configuration Stored(ulong version = 3, string? hash = "0badc0de", string sender = "billing@example.com", DateTimeOffset? modified = null)
    {
        return new Configuration
        {
            AnnotationKey = Key,
            Version = version,
            Content = new JObject { ["sender"] = sender, ["host"] = "@db.host" },
            Modified = AuditStamp.Of(AuditActor.System, modified ?? DateTimeOffset.UnixEpoch),
            Hash = hash,
        };
    }

    // The reads of the conditional handlers; every other member fails the test. A proxy follows interface changes by itself.
    public class ConfigurationProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        // includeSecrets of every resolve
        public List<bool> IncludeSecrets { get; } = [];

        public Func<Configuration?> Stored { get; set; } = () => null;

        // null: the document has no bindings
        public Func<Configuration, bool, Configuration>? Resolve { get; set; }

        // what a resolve records into the collector, after a scope carried it; null: the collector is ignored
        public Action<ConfigurationProxy, BindingDependencies>? Record { get; set; }

        // the current version of the inputs: a revalidation is true when every recorded marker equals it
        public string Marker { get; set; } = "\"1\"";

        // the manifests of every revalidation
        public List<IReadOnlyList<BindingDependency>> Revalidated { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var name = targetMethod?.Name ?? string.Empty;
            Calls.Add(name);

            return name switch
            {
                nameof(IConfigurationService.GetRawConfigurationAsync) => Task.FromResult(Stored()),
                nameof(IConfigurationService.HasBindings) => Resolve is not null,
                nameof(IConfigurationService.ResolveConfigurationAsync) => ResolveAsync((Configuration)args![1]!, (bool)args[2]!, (BindingDependencies?)args[3]),
                nameof(IConfigurationService.AreDependenciesUnchangedAsync) => Task.FromResult(Revalidate((IReadOnlyList<BindingDependency>)args![1]!)),
                _ => throw new InvalidOperationException($"{name} must not be called."),
            };
        }

        private Task<Configuration> ResolveAsync(Configuration effective, bool includeSecrets, BindingDependencies? dependencies)
        {
            IncludeSecrets.Add(includeSecrets);

            try
            {
                var resolved = Resolve!(effective, includeSecrets);

                if (dependencies is not null && Record is not null)
                {
                    _ = new BindingScope { Dependencies = dependencies };
                    Record(this, dependencies);
                }

                return Task.FromResult(resolved);
            }
            catch (Exception exception)
            {
                return Task.FromException<Configuration>(exception);
            }
        }

        private bool Revalidate(IReadOnlyList<BindingDependency> dependencies)
        {
            Revalidated.Add(dependencies);
            return dependencies.All(dependency => dependency.Marker == Marker);
        }
    }

    // No annotation is deleted, so a missing configuration is a plain 404.
    public class NoDeletedAnnotations : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name == nameof(IAnnotationService.GetDeletedAnnotationAsync)
                ? Task.FromResult<Annotation?>(null)
                : throw new InvalidOperationException($"{targetMethod?.Name} must not be called.");
        }
    }

    // A source that never binds, to add a name to the registry.
    private sealed class PlainSource : IBindingSource
    {
        public ValueTask<BindingValue?> ResolveAsync(BindingRequest request) => new((BindingValue?)null);
    }

    // A clock that moves only when a test moves it.
    private sealed class SteppingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
