using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The webhooks of a project over fakes (spec 424-49, sections 8.1 to 8.3): the rules of the URL and the other settings,
// the limit per project, the level that protects the secret and the URL, the identities they are bound to, the secret
// answered once, the rotation and its grace, the failures that enabling clears, and the delete with the cursors.
public class WebhookServiceTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string Url = "https://hooks.example.com/services/T000/B000/secret-token?code=abc";

    private static readonly AuditActor Ada = AuditActor.Account("user-ada", "Ada");

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeWebhookEndpointStore _store = new();
    private readonly FakeChangeEventCursorStore _cursors = new();
    private readonly FakeValueProtector _protector = new();
    private readonly FakeKeyValuePolicies _policies = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_StoresTheSecretAndTheUrlProtected_AndAnswersTheSecretOnce()
    {
        var created = await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Description = "  Slack  " }, Ada, Cancellation);

        WebhookService.IsValidId(created.Id).ShouldBeTrue();
        created.Secret.ShouldStartWith(WebhookSecrets.Prefix);
        WebhookSecrets.TryGetKey(created.Secret, out var key).ShouldBeTrue();
        key.Length.ShouldBe(32);
        created.Endpoint.ShouldBe("https://hooks.example.com/…");
        created.Fingerprint.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Url)))[..16]);
        created.Description.ShouldBe("Slack");
        created.Views.ShouldBeEmpty();
        created.Types.ShouldBeEmpty();
        created.Enabled.ShouldBeTrue();
        created.SecretVersion.ShouldBe(1UL);
        created.Protection.ShouldBe(KeyValueProtection.Standard);
        created.Created.ShouldBe(AuditStamp.Of(Ada, _time.Now));
        created.Modified.ShouldBe(created.Created);

        var stored = _store.Single();
        stored.Url.Protection.ShouldBe(KeyValueProtection.Standard);
        stored.Secret.Protection.ShouldBe(KeyValueProtection.Standard);
        stored.UrlHost.ShouldBe("hooks.example.com");
        JsonSerializer.Serialize(stored).ShouldNotContain("secret-token");
        JsonSerializer.Serialize(stored).ShouldNotContain(created.Secret);
        _protector.Protected.Select(call => call.Identity).ShouldBe(
        [
            new KeyValueIdentity(Organization, Project, "$webhooks", $"$webhook.{created.Id}.secret", 1),
            new KeyValueIdentity(Organization, Project, "$webhooks", $"$webhook.{created.Id}.url", 1),
        ]);

        // the deliveries read both back under the same identities
        (await Service().GetUrlAsync(stored, Cancellation)).ShouldBe(Url);
        Keys(await Service().GetSigningKeysAsync(stored, Cancellation)).ShouldBe([Convert.ToBase64String(key)]);

        // the first Standard secret records the project's Standard key, as the first Standard key/value does
        _policies.StandardKeyRecords.ShouldBe(1);
    }

    [Fact]
    public async Task TheModels_ShowNeitherTheUrlNorTheSecret()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);

        var list = JsonSerializer.Serialize(await service.ListAsync(Organization, Project, Cancellation));
        var single = JsonSerializer.Serialize(await service.GetAsync(Organization, Project, created.Id, Cancellation));

        foreach (var json in new[] { list, single })
        {
            json.ShouldNotContain("secret-token");
            json.ShouldNotContain("services/T000");
            json.ShouldNotContain(WebhookSecrets.Prefix);
            json.ShouldContain(created.Fingerprint);
        }

        typeof(Webhook).GetProperties().Select(property => property.Name).ShouldNotContain("Url");
        typeof(Webhook).GetProperties().Select(property => property.Name).ShouldNotContain("Secret");
    }

    [Fact]
    public async Task Create_WithAStandardKeyRecordedAlready_DoesNotRecordItAgain_AndAFailureToRecordIsOnlyLogged()
    {
        _policies.Policy = new KeyValuePolicy
        {
            Standard = new ProtectionKeyInfo { KeyId = "https://fake.vault.local/keys/kek", CurrentKeyVersion = "1" },
        };
        await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        _policies.StandardKeyRecords.ShouldBe(0);

        _policies.Policy = KeyValuePolicyDefaults.Create();
        _policies.FailToRecordStandardKey = true;
        await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        _policies.StandardKeyRecords.ShouldBe(1);
        _store.All.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("http://hooks.example.com/x", "it must use https.")]
    [InlineData("https://hooks.example.com:8443/x", "it must use port 443.")]
    [InlineData("https://203.0.113.7/x", "its host must be a DNS name, not an IP address.")]
    [InlineData("https://[2001:db8::1]/x", "its host must be a DNS name, not an IP address.")]
    [InlineData("https://user:password@hooks.example.com/x", "it must not carry user information.")]
    [InlineData("https://hooks.example.com/x#secret-token", "it must not have a fragment.")]
    [InlineData("hooks.example.com/x", "it must be an absolute URL.")]
    [InlineData("secret-token/relative", "it must be an absolute URL.")]
    public async Task Create_AUrlAgainstTheRules_IsInvalidWebhookUrl_WithoutTheUrlInTheMessage(string url, string reason)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = url }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhookUrl);
        exception.Message.ShouldBe($"The URL of the webhook is not valid: {reason}");
        exception.Message.ShouldNotContain("secret-token");
        exception.Message.ShouldNotContain("hooks.example.com");
        NothingWasProtectedOrStored();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Create_WithoutAUrl_IsInvalidWebhookUrl(string? url)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = url! }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhookUrl);
        exception.Message.ShouldBe("The URL of a webhook is required.");
        NothingWasProtectedOrStored();
    }

    [Fact]
    public async Task Create_AUrlOfMoreThan2048Characters_IsInvalidWebhookUrl()
    {
        var longest = "https://hooks.example.com/" + new string('a', WebhookRules.MaxUrlLength - "https://hooks.example.com/".Length);
        await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = longest }, Ada, Cancellation);

        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = longest + "a" }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhookUrl);
        exception.Message.ShouldBe("The URL of the webhook is not valid: it is longer than 2,048 characters.");
    }

    // A query is allowed (Teams and Azure Functions put their keys in it); the URL is stored as it was sent, trimmed.
    [Fact]
    public async Task Create_AUrlWithAQuery_IsTaken_Trimmed()
    {
        var service = Service();

        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = $"  {Url}  " }, Ada, Cancellation);

        (await service.GetUrlAsync(_store.Single(), Cancellation)).ShouldBe(Url);
        created.Fingerprint.ShouldBe(WebhookRules.GetFingerprint(Url));
    }

    // Webhooks:AllowPrivateNetworks lifts https, the port and the DNS host, for local work.
    [Theory]
    [InlineData("http://localhost:7071/api/hooks", "http://localhost:7071/…")]
    [InlineData("http://127.0.0.1:8080/hooks", "http://127.0.0.1:8080/…")]
    [InlineData("https://[::1]/hooks", "https://[::1]/…")]
    public async Task Create_WithPrivateNetworksAllowed_TakesLocalUrls(string url, string endpoint)
    {
        var created = await Service(new ChangeEventWebhookOptions { AllowPrivateNetworks = true })
            .CreateAsync(Organization, Project, new WebhookCreate { Url = url }, Ada, Cancellation);

        created.Endpoint.ShouldBe(endpoint);
    }

    [Fact]
    public async Task Create_TheViewsAndTypes_AreTakenOnceEach_InLowerCase()
    {
        var created = await Service().CreateAsync(
            Organization,
            Project,
            new WebhookCreate
            {
                Url = Url,
                Views = ["default", " staging ", "default"],
                Types = ["Annotation", "configuration.changed", "annotation", " KeyValue "],
                IncludeActor = true,
                Enabled = false,
            },
            Ada,
            Cancellation);

        created.Views.ShouldBe(["default", "staging"]);
        created.Types.ShouldBe(["annotation", "configuration.changed", "keyvalue"]);
        created.IncludeActor.ShouldBeTrue();
        created.Enabled.ShouldBeFalse();

        var stored = _store.Single();
        stored.Covers("default").ShouldBeTrue();
        stored.Covers("production").ShouldBeFalse();
        stored.GetTypeFilter().ShouldNotBeNull().Matches(ChangeEventTypes.ToFullType(ChangeEventTypes.AnnotationDeleted)).ShouldBeTrue();
        stored.GetTypeFilter()!.Matches(ChangeEventTypes.ToFullType(ChangeEventTypes.KeyValueChanged)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("pro/duction")]
    [InlineData(@"pro\duction")]
    [InlineData("pro?duction")]
    [InlineData("pro#duction")]
    [InlineData("pro\tduction")]
    [InlineData("   ")]
    public async Task Create_AViewNameThatIsNotValid_IsInvalidName(string view)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = [view] }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        NothingWasProtectedOrStored();
    }

    // A view created before the name rule keeps working, so a webhook can take it, as the watch can.
    [Theory]
    [InlineData("Production")]
    [InlineData("prod_eu")]
    [InlineData("x")]
    [InlineData("pro.duction")]
    public async Task Create_AViewNamedBeforeTheNameRule_IsTaken(string view)
    {
        var created = await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = [view, "default"] }, Ada, Cancellation);

        created.Views.ShouldBe([view, "default"]);
        _store.Single().Covers(view).ShouldBeTrue();
        _store.Single().Covers(view.ToLowerInvariant() + "-other").ShouldBeFalse();
    }

    [Fact]
    public async Task Create_AViewNameLongerThanACursorIdTakes_IsInvalidName()
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = [new string('v', WebhookRules.MaxViewNameLength + 1)] }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        NothingWasProtectedOrStored();
    }

    [Theory]
    [InlineData("annotations")]
    [InlineData("configuration.updated")]
    [InlineData("net.42for.storyteller.keyvalue.changed")]
    public async Task Create_AnUnknownType_IsInvalidEventType(string type)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Types = ["annotation", type] }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidEventType);
        exception.Message.ShouldContain($"'{type}'");
        NothingWasProtectedOrStored();
    }

    [Fact]
    public async Task Create_TooManyViewsOrALongDescription_IsInvalidWebhook()
    {
        var views = Enumerable.Range(0, WebhookRules.MaxViews + 1).Select(index => $"view-{index}").ToList();

        var tooManyViews = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = views }, Ada, Cancellation));
        var longDescription = await Should.ThrowAsync<InvalidInputException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Description = new string('d', WebhookRules.MaxDescriptionLength + 1) }, Ada, Cancellation));

        tooManyViews.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhook);
        longDescription.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhook);
        NothingWasProtectedOrStored();

        await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = views.Take(WebhookRules.MaxViews).ToList(), Description = new string('d', WebhookRules.MaxDescriptionLength) }, Ada, Cancellation);
    }

    [Fact]
    public async Task Create_AboveTheLimitOfTheProject_IsWebhookLimitReached_AndOtherProjectsAreNotCounted()
    {
        var service = Service(new ChangeEventWebhookOptions { MaxPerProject = 2 });
        await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);

        var exception = await Should.ThrowAsync<ConflictException>(
            () => service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.WebhookLimitReached);
        await service.CreateAsync(Organization, "billing", new WebhookCreate { Url = Url }, Ada, Cancellation);
        _store.All.Count.ShouldBe(3);
    }

    // The project's default secret level when the server encrypts it and it is allowed, else the first allowed of Standard,
    // Hsm and Byok.
    [Theory]
    [InlineData(KeyValueProtection.Standard, new[] { KeyValueProtection.Public, KeyValueProtection.Standard }, KeyValueProtection.Standard)]
    [InlineData(KeyValueProtection.Hsm, new[] { KeyValueProtection.Standard, KeyValueProtection.Hsm }, KeyValueProtection.Hsm)]
    [InlineData(KeyValueProtection.Byok, new[] { KeyValueProtection.Byok, KeyValueProtection.Standard }, KeyValueProtection.Byok)]
    [InlineData(KeyValueProtection.Hyok, new[] { KeyValueProtection.Hyok, KeyValueProtection.Hsm, KeyValueProtection.Standard }, KeyValueProtection.Standard)]
    [InlineData(KeyValueProtection.Standard, new[] { KeyValueProtection.Public, KeyValueProtection.Byok, KeyValueProtection.Hsm }, KeyValueProtection.Hsm)]
    [InlineData(KeyValueProtection.Public, new[] { KeyValueProtection.Public, KeyValueProtection.Byok }, KeyValueProtection.Byok)]
    public async Task Create_ProtectsAtTheLevelOfThePolicy(KeyValueProtection defaultLevel, KeyValueProtection[] allowed, KeyValueProtection expected)
    {
        _policies.Policy = new KeyValuePolicy { DefaultSecretProtection = defaultLevel, AllowedProtections = allowed };

        var created = await Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);

        created.Protection.ShouldBe(expected);
        _protector.Protected.Select(call => call.Protection).ShouldAllBe(level => level == expected);
        _policies.StandardKeyRecords.ShouldBe(expected == KeyValueProtection.Standard ? 1 : 0);
    }

    [Fact]
    public async Task Create_InAProjectThatAllowsNoServerLevel_IsProtectionNotAllowed()
    {
        _policies.Policy = new KeyValuePolicy { DefaultSecretProtection = KeyValueProtection.Hyok, AllowedProtections = [KeyValueProtection.Public, KeyValueProtection.Hyok] };

        var exception = await Should.ThrowAsync<ConflictException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.ProtectionNotAllowed);
        NothingWasProtectedOrStored();
    }

    [Fact]
    public async Task Create_WithALevelTheDeploymentHasNoKeyFor_IsProtectionNotConfigured()
    {
        _policies.Policy = new KeyValuePolicy { DefaultSecretProtection = KeyValueProtection.Hsm, AllowedProtections = [KeyValueProtection.Hsm] };
        _protector.Configured.Remove(KeyValueProtection.Hsm);

        var exception = await Should.ThrowAsync<FeatureNotConfiguredException>(
            () => Service().CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.ProtectionNotConfigured);
        _store.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Rotate_GivesANewSecret_AndThePreviousOneSignsBesideItForTheGrace()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        WebhookSecrets.TryGetKey(created.Secret, out var firstKey).ShouldBeTrue();
        _time.Now = _time.Now.AddHours(1);

        var rotated = await service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);

        rotated.Secret.ShouldNotBe(created.Secret);
        rotated.SecretVersion.ShouldBe(2UL);
        rotated.PreviousSecretValidUntil.ShouldBe(_time.Now.AddHours(24));
        rotated.Modified.ShouldBe(AuditStamp.Of(Ada, _time.Now));
        rotated.Created.ShouldBe(created.Created);
        rotated.Fingerprint.ShouldBe(created.Fingerprint);
        WebhookSecrets.TryGetKey(rotated.Secret, out var secondKey).ShouldBeTrue();
        _protector.Protected[^1].Identity.ShouldBe(new KeyValueIdentity(Organization, Project, "$webhooks", $"$webhook.{created.Id}.secret", 2));

        var stored = _store.Single();
        stored.PreviousSecret.ShouldNotBeNull().Version.ShouldBe(1UL);
        Keys(await service.GetSigningKeysAsync(stored, Cancellation)).ShouldBe([Convert.ToBase64String(secondKey), Convert.ToBase64String(firstKey)]);

        // the grace ends: only the new secret signs
        _time.Now = stored.PreviousSecret.ValidUntil;
        Keys(await service.GetSigningKeysAsync(stored, Cancellation)).ShouldBe([Convert.ToBase64String(secondKey)]);
    }

    [Fact]
    public async Task Rotate_WithoutAGrace_KeepsNoPreviousSecret()
    {
        var service = Service(new ChangeEventWebhookOptions { SecretGraceHours = 0 });
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);

        var rotated = await service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);

        rotated.PreviousSecretValidUntil.ShouldBeNull();
        _store.Single().PreviousSecret.ShouldBeNull();
        (await service.GetSigningKeysAsync(_store.Single(), Cancellation)).ShouldHaveSingleItem();
    }

    // A second rotation within the grace ends the first one's: only the secret just before signs beside the new one.
    [Fact]
    public async Task Rotate_Twice_KeepsOnlyTheSecretJustBefore()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var second = await service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);
        var third = await service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);

        WebhookSecrets.TryGetKey(second.Secret, out var secondKey).ShouldBeTrue();
        WebhookSecrets.TryGetKey(third.Secret, out var thirdKey).ShouldBeTrue();
        third.SecretVersion.ShouldBe(3UL);
        Keys(await service.GetSigningKeysAsync(_store.Single(), Cancellation)).ShouldBe([Convert.ToBase64String(thirdKey), Convert.ToBase64String(secondKey)]);
    }

    [Fact]
    public async Task Rotate_AtTheLevelThePolicyGivesNow()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        _policies.Policy = new KeyValuePolicy { DefaultSecretProtection = KeyValueProtection.Hsm, AllowedProtections = [KeyValueProtection.Hsm] };

        var rotated = await service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation);

        rotated.Protection.ShouldBe(KeyValueProtection.Hsm);
        var stored = _store.Single();
        stored.Secret.Protection.ShouldBe(KeyValueProtection.Hsm);
        stored.PreviousSecret!.Value.Protection.ShouldBe(KeyValueProtection.Standard);
        stored.Url.Protection.ShouldBe(KeyValueProtection.Standard);
        (await service.GetSigningKeysAsync(stored, Cancellation)).Count.ShouldBe(2);
        (await service.GetUrlAsync(stored, Cancellation)).ShouldBe(Url);
    }

    [Fact]
    public async Task Enabling_ClearsTheFailedDeliveriesAndWhyItWasDisabled()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var failure = new WebhookFailure { At = _time.Now, Status = 410, Message = "The receiver answered 410 Gone." };
        _store.Put(_store.Single() with { Enabled = false, DisabledReason = "The receiver answered 410 Gone.", FailedDeliveries = 5, LastFailure = failure });

        // still disabled: nothing of the deliveries changes
        var stillDisabled = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Enabled = false, Description = "x" }, Ada, Cancellation);
        stillDisabled.FailedDeliveries.ShouldBe(5);
        stillDisabled.DisabledReason.ShouldNotBeNull();

        var enabled = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Enabled = true }, Ada, Cancellation);

        enabled.Enabled.ShouldBeTrue();
        enabled.FailedDeliveries.ShouldBe(0);
        enabled.DisabledReason.ShouldBeNull();
        enabled.LastFailure.ShouldBe(failure);
        enabled.Description.ShouldBeNull();
    }

    // Enabled again, or with a new URL, the receiver is fixed or another one: the generation moves (the pages that failed
    // are tried again at once), the pause after a timeout ends, and a new URL clears the failures of the old one.
    [Fact]
    public async Task EnablingOrANewUrl_RaisesTheGeneration_AndEndsThePause_AndANewUrlClearsTheFailures()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var pausedUntil = _time.Now.AddSeconds(20);
        _store.Single().Generation.ShouldBe(0UL);

        // an edit of an enabled webhook with the same URL keeps all of it
        _store.Put(_store.Single() with { FailedDeliveries = 2, PausedUntil = pausedUntil });
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = Url, Description = "same" }, Ada, Cancellation);
        _store.Single().Generation.ShouldBe(0UL);
        _store.Single().PausedUntil.ShouldBe(pausedUntil);
        _store.Single().FailedDeliveries.ShouldBe(2);

        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = "https://fixed.example.org/hooks/1" }, Ada, Cancellation);
        _store.Single().Generation.ShouldBe(1UL);
        _store.Single().PausedUntil.ShouldBeNull();
        _store.Single().FailedDeliveries.ShouldBe(0);

        _store.Put(_store.Single() with { Enabled = false, DisabledReason = "5 deliveries in a row failed.", PausedUntil = pausedUntil });
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = "https://fixed.example.org/hooks/1", Enabled = true }, Ada, Cancellation);
        _store.Single().Generation.ShouldBe(2UL);
        _store.Single().PausedUntil.ShouldBeNull();

        // disabling moves nothing: enabling does
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Enabled = false }, Ada, Cancellation);
        _store.Single().Generation.ShouldBe(2UL);
    }

    // The cursors of the views a webhook stops taking go, and so do stale ones of views it takes anew, so a view taken again
    // starts at its next signal instead of resending the time it was left out; the views it keeps keep their cursors.
    [Fact]
    public async Task ChangingTheViews_DeletesTheCursorsOfTheViewsLeftOutOrTakenAnew()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = ["prod", "staging"] }, Ada, Cancellation);
        var other = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        ChangeEventCursorKey Key(string id, string view) => ChangeEventCursorKey.Webhook(Organization, Project, id, view);

        foreach (var key in new[] { Key(created.Id, "prod"), Key(created.Id, "staging"), Key(created.Id, "qa"), Key(other.Id, "staging") })
        {
            _cursors.Put(new ChangeEventCursor { Key = key, DeliveredThrough = 7 });
        }

        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Views = ["prod", "qa"] }, Ada, Cancellation);

        _cursors[Key(created.Id, "prod")].ShouldNotBeNull();
        _cursors[Key(created.Id, "staging")].ShouldBeNull("left out");
        _cursors[Key(created.Id, "qa")].ShouldBeNull("taken anew: a cursor from before is stale");
        _cursors[Key(other.Id, "staging")].ShouldNotBeNull("another webhook's");

        // every view again: the views it did not take before lose their cursors, prod keeps its own
        _cursors.Put(new ChangeEventCursor { Key = Key(created.Id, "hr"), DeliveredThrough = 3 });
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate(), Ada, Cancellation);
        _cursors[Key(created.Id, "prod")].ShouldNotBeNull();
        _cursors[Key(created.Id, "hr")].ShouldBeNull();

        // the same views: nothing is deleted
        _cursors.Put(new ChangeEventCursor { Key = Key(created.Id, "hr"), DeliveredThrough = 3 });
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Description = "renamed" }, Ada, Cancellation);
        _cursors[Key(created.Id, "hr")].ShouldNotBeNull();
    }

    // An enabled webhook keeps the count of its failed deliveries in a row when a user edits it.
    [Fact]
    public async Task Update_OfAnEnabledWebhook_KeepsItsFailedDeliveries()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        _store.Put(_store.Single() with { FailedDeliveries = 3 });

        var updated = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Description = "renamed" }, Ada, Cancellation);

        updated.FailedDeliveries.ShouldBe(3);
        updated.Description.ShouldBe("renamed");
    }

    [Fact]
    public async Task Update_WithoutAUrlOrWithTheSameOne_KeepsTheProtectedUrl_AndANewOneIsProtectedAgain()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        var protections = _protector.Protected.Count;

        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Description = "a" }, Ada, Cancellation);
        await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = Url, Description = "b" }, Ada, Cancellation);

        _protector.Protected.Count.ShouldBe(protections);
        _store.Single().UrlVersion.ShouldBe(1UL);

        const string newUrl = "https://other.example.org/hooks/42";
        var updated = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = newUrl }, Ada, Cancellation);

        updated.Endpoint.ShouldBe("https://other.example.org/…");
        updated.Fingerprint.ShouldBe(WebhookRules.GetFingerprint(newUrl));
        var stored = _store.Single();
        stored.UrlVersion.ShouldBe(2UL);
        stored.UrlHost.ShouldBe("other.example.org");
        _protector.Protected[^1].Identity.ShouldBe(new KeyValueIdentity(Organization, Project, "$webhooks", $"$webhook.{created.Id}.url", 2));
        (await service.GetUrlAsync(stored, Cancellation)).ShouldBe(newUrl);
    }

    [Fact]
    public async Task Update_ThatChangesNothing_WritesNothing()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url, Views = ["default"], Types = ["annotation"] }, Ada, Cancellation);
        _time.Now = _time.Now.AddMinutes(5);

        var updated = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Url = Url, Views = ["default"], Types = ["Annotation"] }, Ada, Cancellation);

        updated.Modified.ShouldBe(created.Modified);
        _store.Calls.ShouldNotContain(call => call.StartsWith("replace:", StringComparison.Ordinal));
    }

    // A delivery that moves the webhook between the read and the write of a user: the change is applied to the new state.
    [Fact]
    public async Task Update_AfterAConcurrentChange_IsAppliedAgain_AndGivesUpAfterThreeTries()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);
        _store.ConcurrentChangesLeft = 2;

        var updated = await service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Description = "after" }, Ada, Cancellation);

        updated.Description.ShouldBe("after");
        updated.FailedDeliveries.ShouldBe(2, "the deliveries' changes are kept");

        _store.ConcurrentChangesLeft = 3;
        var exception = await Should.ThrowAsync<ConflictException>(
            () => service.UpdateAsync(Organization, Project, created.Id, new WebhookUpdate { Description = "lost" }, Ada, Cancellation));
        exception.ErrorCode.ShouldBe(ErrorCodes.Conflict);

        _store.ConcurrentChangesLeft = 3;
        await Should.ThrowAsync<ConflictException>(() => service.RotateSecretAsync(Organization, Project, created.Id, Ada, Cancellation));
    }

    [Fact]
    public async Task Delete_RemovesTheWebhookAndItsCursors()
    {
        var service = Service();
        var created = await service.CreateAsync(Organization, Project, new WebhookCreate { Url = Url }, Ada, Cancellation);

        await service.DeleteAsync(Organization, Project, created.Id, Cancellation);

        _store.All.ShouldBeEmpty();
        _store.DeletedCursorsOf.ShouldBe([created.Id]);
        (await Should.ThrowAsync<NotFoundException>(() => service.DeleteAsync(Organization, Project, created.Id, Cancellation))).ErrorCode.ShouldBe(ErrorCodes.WebhookNotFound);
    }

    // An id that is no webhook id is not found, without a read.
    [Theory]
    [InlineData("0b7c5d0e-3a5f-4f52-9a3e-6d1e2f3a4b5c")]
    [InlineData("0B7C5D0E3A5F4F529A3E6D1E2F3A4B5C")]
    [InlineData("whk.0b7c5d0e3a5f4f529a3e6d1e2f3a4b5c")]
    [InlineData("nope")]
    public async Task AnIdThatIsNoWebhookId_IsNotFound_WithoutARead(string id)
    {
        var service = Service();

        foreach (var call in new Func<Task>[]
                 {
                     () => service.GetAsync(Organization, Project, id, Cancellation),
                     () => service.UpdateAsync(Organization, Project, id, new WebhookUpdate(), Ada, Cancellation),
                     () => service.RotateSecretAsync(Organization, Project, id, Ada, Cancellation),
                     () => service.DeleteAsync(Organization, Project, id, Cancellation),
                 })
        {
            (await Should.ThrowAsync<NotFoundException>(call)).ErrorCode.ShouldBe(ErrorCodes.WebhookNotFound);
        }

        _store.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Secrets_AreWhsecAndThe32BytesOfTheirKey()
    {
        var secret = WebhookSecrets.Generate();

        secret.Length.ShouldBe(WebhookSecrets.Prefix.Length + 44);
        WebhookSecrets.TryGetKey(secret, out var key).ShouldBeTrue();
        Convert.ToBase64String(key).ShouldBe(secret[WebhookSecrets.Prefix.Length..]);
        WebhookSecrets.Generate().ShouldNotBe(secret);

        // the example secret of Standard Webhooks
        WebhookSecrets.TryGetKey("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", out _).ShouldBeFalse("its key has 24 bytes, not 32");
        WebhookSecrets.TryGetKey("whsec_" + Convert.ToBase64String(new byte[33]), out _).ShouldBeFalse();
        WebhookSecrets.TryGetKey(Convert.ToBase64String(new byte[32]), out _).ShouldBeFalse();
        WebhookSecrets.TryGetKey("whsec_not base64", out _).ShouldBeFalse();
    }

    [Fact]
    public void AddChangeEvents_RegistersTheWebhookService()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWebhookEndpointStore>(_store);
        services.AddSingleton<IChangeEventCursorStore>(_cursors);
        services.AddSingleton<IValueProtector>(_protector);
        services.AddSingleton<IKeyValuePolicyStore>(_policies);
        services.AddSingleton<IChangeEventLog>(new FakeChangeEventLog());
        services.AddSingleton<IChangeRecordParking>(new FakeChangeRecordParking());
        services.AddSingleton<IChangeRecordReader>(new FakeChangeRecordReader());
        services.AddChangeEvents(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<WebhookService>().ShouldNotBeNull();
    }

    private static IReadOnlyList<string> Keys(IReadOnlyList<byte[]> keys) => keys.Select(Convert.ToBase64String).ToList();

    private WebhookService Service(ChangeEventWebhookOptions? webhooks = null)
    {
        return new WebhookService(
            _store,
            _cursors,
            _protector,
            _policies,
            Options.Create(new ChangeEventsOptions { Enabled = true, Webhooks = webhooks ?? new ChangeEventWebhookOptions() }),
            _policies,
            _time);
    }

    private void NothingWasProtectedOrStored()
    {
        _protector.Protected.ShouldBeEmpty();
        _store.All.ShouldBeEmpty();
    }
}
