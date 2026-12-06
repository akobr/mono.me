using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The webhooks of a project's change events (spec 424-49, sections 8.1 to 8.3): their rules, the limit per project, and
// the signing secret and the URL protected like a key/value secret. The level is the project's default secret level when
// the server encrypts it (Standard, Hsm, Byok) and it is allowed, else the first allowed of those; a project that allows
// none is refused (409 ProtectionNotAllowed), and a level the deployment has no key for is refused by the protector (501
// ProtectionNotConfigured). The API checks who may call before anything here runs; the deliveries read the URL and the
// signing keys back through GetUrlAsync and GetSigningKeysAsync.
public sealed class WebhookService
{
    // The view of the protection identities: a name no view or key can take ('$').
    public const string ProtectionView = "$webhooks";

    // A user's write meets a delivery that moved the webhook's state in between: read again and apply the change once more.
    private const int MaxWriteAttempts = 3;

    // The levels whose plaintext the server reads to sign and to post, in the order the first allowed one is taken.
    private static readonly KeyValueProtection[] ServerLevels = [KeyValueProtection.Standard, KeyValueProtection.Hsm, KeyValueProtection.Byok];

    private readonly IWebhookEndpointStore _endpoints;
    private readonly IChangeEventCursorStore _cursors;
    private readonly IValueProtector _protector;
    private readonly IKeyValuePolicyStore _policies;
    private readonly IKeyValueMaintenanceService? _maintenance;
    private readonly ChangeEventsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WebhookService> _logger;

    public WebhookService(
        IWebhookEndpointStore endpoints,
        IChangeEventCursorStore cursors,
        IValueProtector protector,
        IKeyValuePolicyStore policies,
        IOptions<ChangeEventsOptions> options,
        IKeyValueMaintenanceService? maintenance = null,
        TimeProvider? timeProvider = null,
        ILogger<WebhookService>? logger = null)
    {
        _endpoints = endpoints;
        _cursors = cursors;
        _protector = protector;
        _policies = policies;
        _maintenance = maintenance;
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<WebhookService>.Instance;
    }

    private ChangeEventWebhookOptions Webhooks => _options.Webhooks ?? new ChangeEventWebhookOptions();

    // A webhook id: a GUID in its 32-digit lower-case form.
    public static bool IsValidId(string? id)
    {
        return id is { Length: 32 }
               && Guid.TryParseExact(id, "N", out _)
               && id.All(character => !char.IsUpper(character));
    }

    // The identity a signing secret of the version is protected under: (organization, project, "$webhooks",
    // "$webhook.{id}.secret", version).
    public static KeyValueIdentity SecretIdentity(string organization, string project, string id, ulong version)
    {
        return new KeyValueIdentity(organization, project, ProtectionView, $"$webhook.{id}.secret", version);
    }

    // The identity a URL of the version is protected under: (organization, project, "$webhooks", "$webhook.{id}.url", version).
    public static KeyValueIdentity UrlIdentity(string organization, string project, string id, ulong version)
    {
        return new KeyValueIdentity(organization, project, ProtectionView, $"$webhook.{id}.url", version);
    }

    // The level of a new secret or URL under the project's policy (see the class).
    public static KeyValueProtection ChooseProtection(KeyValuePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.DefaultSecretProtection.IsServerSideEncrypted() && policy.AllowedProtections.Contains(policy.DefaultSecretProtection))
        {
            return policy.DefaultSecretProtection;
        }

        foreach (var level in ServerLevels)
        {
            if (policy.AllowedProtections.Contains(level))
            {
                return level;
            }
        }

        throw new ConflictException(
            "The project allows none of the levels Standard, Hsm and Byok, which protect the signing secret and the URL of a webhook. Allow one of them in its key/value policy.",
            ErrorCodes.ProtectionNotAllowed);
    }

    public static Webhook ToModel(WebhookEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        return new Webhook
        {
            Id = endpoint.Id,
            Endpoint = endpoint.Endpoint,
            Fingerprint = endpoint.UrlFingerprint,
            Description = endpoint.Description,
            Views = endpoint.Views,
            Types = endpoint.Types,
            IncludeActor = endpoint.IncludeActor,
            Enabled = endpoint.Enabled,
            DisabledReason = endpoint.DisabledReason,
            FailedDeliveries = endpoint.FailedDeliveries,
            LastFailure = endpoint.LastFailure,
            SecretVersion = endpoint.SecretVersion,
            PreviousSecretValidUntil = endpoint.PreviousSecret?.ValidUntil,
            Protection = endpoint.Protection,
            Created = endpoint.Created,
            Modified = endpoint.Modified,
        };
    }

    public async Task<IReadOnlyList<Webhook>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        var endpoints = await _endpoints.ListAsync(organization, project, cancellationToken);
        return endpoints.Select(ToModel).ToList();
    }

    // 404 WebhookNotFound when it does not exist.
    public async Task<Webhook> GetAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        return ToModel(await FindAsync(organization, project, id, cancellationToken) ?? throw NotFound(id));
    }

    // Null when the webhook does not exist, also for an id that is not a webhook id.
    public Task<WebhookEndpoint?> FindAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        return IsValidId(id)
            ? _endpoints.GetAsync(organization, project, id, cancellationToken)
            : Task.FromResult<WebhookEndpoint?>(null);
    }

    // The settings checked by WebhookRules, then the limit of the project; the answer carries the signing secret, the only
    // time the API shows it.
    public async Task<WebhookWithSecret> CreateAsync(
        string organization,
        string project,
        WebhookCreate create,
        AuditActor actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var settings = WebhookRules.Validate(create, Webhooks.AllowPrivateNetworks);
        var url = settings.Url!;

        // Counted from the store, so instances that create at once pass the limit by one or two at most.
        if (await _endpoints.CountAsync(organization, project, cancellationToken) >= Webhooks.MaxPerProject)
        {
            throw new ConflictException(
                $"The project has the most webhooks it may have ({Webhooks.MaxPerProject}); delete one first.",
                ErrorCodes.WebhookLimitReached);
        }

        var policy = await _policies.GetAsync(organization, project, cancellationToken);
        var protection = ChooseProtection(policy);
        var id = Guid.NewGuid().ToString("N");
        var secret = WebhookSecrets.Generate();
        var storedSecret = await _protector.ProtectAsync(SecretIdentity(organization, project, id, 1), protection, secret, null, cancellationToken);
        var storedUrl = await _protector.ProtectAsync(UrlIdentity(organization, project, id, 1), protection, url, null, cancellationToken);
        var stamp = AuditStamp.Of(actor, _timeProvider.GetUtcNow());

        var stored = await _endpoints.CreateAsync(
            new WebhookEndpoint
            {
                Organization = organization,
                Project = project,
                Id = id,
                Url = storedUrl,
                UrlVersion = 1,
                UrlHost = WebhookRules.GetHost(url),
                UrlFingerprint = WebhookRules.GetFingerprint(url),
                Endpoint = WebhookRules.GetEndpoint(url),
                Description = settings.Description,
                Views = settings.Views,
                Types = settings.Types,
                IncludeActor = settings.IncludeActor,
                Enabled = settings.Enabled,
                Secret = storedSecret,
                SecretVersion = 1,
                Protection = protection,
                Created = stamp,
                Modified = stamp,
            },
            cancellationToken);

        _logger.LogInformation(
            "Webhook {WebhookId} of {Organization}/{Project} created for {Host} ({Fingerprint}), protected at {Protection}",
            id,
            organization,
            project,
            stored.UrlHost,
            stored.UrlFingerprint,
            protection);
        await RecordStandardKeyAsync(organization, project, protection, policy, cancellationToken);
        return new WebhookWithSecret(ToModel(stored), secret);
    }

    // Replaces the settings; a new URL is protected again, an unchanged one is kept. Enabling a disabled webhook clears its
    // failed deliveries and why it was disabled; enabling it or giving it a new URL (the receiver is fixed, or another one)
    // also raises its Generation, so the pages that failed are tried again at once and their attempts start over, and ends
    // the pause after a timeout. The cursors of the views it no longer takes (or newly takes) are deleted, so a view taken
    // again starts at its next signal instead of resending the events of the time it was left out.
    public async Task<Webhook> UpdateAsync(
        string organization,
        string project,
        string id,
        WebhookUpdate update,
        AuditActor actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var settings = WebhookRules.Validate(update, Webhooks.AllowPrivateNetworks);

        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await FindAsync(organization, project, id, cancellationToken) ?? throw NotFound(id);
            var next = existing with
            {
                Description = settings.Description,
                Views = settings.Views,
                Types = settings.Types,
                IncludeActor = settings.IncludeActor,
                Enabled = settings.Enabled,
            };
            var enabling = !existing.Enabled && settings.Enabled;

            if (enabling)
            {
                next = next with { FailedDeliveries = 0, DisabledReason = null };
            }

            KeyValuePolicy? policy = null;
            KeyValueProtection? urlProtection = null;

            if (settings.Url is { } url && !string.Equals(WebhookRules.GetFingerprint(url), existing.UrlFingerprint, StringComparison.Ordinal))
            {
                policy = await _policies.GetAsync(organization, project, cancellationToken);
                urlProtection = ChooseProtection(policy);
                var version = existing.UrlVersion + 1;
                next = next with
                {
                    Url = await _protector.ProtectAsync(UrlIdentity(organization, project, id, version), urlProtection.Value, url, null, cancellationToken),
                    UrlVersion = version,
                    UrlHost = WebhookRules.GetHost(url),
                    UrlFingerprint = WebhookRules.GetFingerprint(url),
                    Endpoint = WebhookRules.GetEndpoint(url),

                    // another receiver: the failures in a row were the old one's
                    FailedDeliveries = 0,
                };
            }

            if (IsUnchanged(existing, next))
            {
                return ToModel(existing);
            }

            if (enabling || next.UrlVersion != existing.UrlVersion)
            {
                next = next with { Generation = existing.Generation + 1, PausedUntil = null };
            }

            var stored = await _endpoints.TryReplaceAsync(next with { Modified = AuditStamp.Of(actor, _timeProvider.GetUtcNow()) }, cancellationToken);

            if (stored is null)
            {
                continue;
            }

            _logger.LogInformation(
                "Webhook {WebhookId} of {Organization}/{Project} updated for {Host} ({Fingerprint}), enabled {Enabled}",
                id,
                organization,
                project,
                stored.UrlHost,
                stored.UrlFingerprint,
                stored.Enabled);

            if (!existing.Views.SequenceEqual(stored.Views, StringComparer.Ordinal))
            {
                // a delivery that read the webhook before this write may still write a cursor of such a view; the next
                // change of the views deletes it, and until then it only holds a recent position
                await _cursors.DeleteWebhookCursorsAsync(
                    organization,
                    project,
                    id,
                    view => !existing.Covers(view) || !stored.Covers(view),
                    cancellationToken);
            }

            if (policy is not null && urlProtection is { } level)
            {
                await RecordStandardKeyAsync(organization, project, level, policy, cancellationToken);
            }

            return ToModel(stored);
        }

        throw Busy(id);
    }

    // A new signing secret, protected at the level the policy gives now; the previous one keeps signing beside it for
    // Webhooks:SecretGraceHours (none with 0), so the receiver can switch without losing a delivery. A second rotation
    // within the grace ends the first one's.
    public async Task<WebhookWithSecret> RotateSecretAsync(
        string organization,
        string project,
        string id,
        AuditActor actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; attempt <= MaxWriteAttempts; attempt++)
        {
            var existing = await FindAsync(organization, project, id, cancellationToken) ?? throw NotFound(id);
            var policy = await _policies.GetAsync(organization, project, cancellationToken);
            var protection = ChooseProtection(policy);
            var version = existing.SecretVersion + 1;
            var secret = WebhookSecrets.Generate();
            var now = _timeProvider.GetUtcNow();
            var grace = TimeSpan.FromHours(Webhooks.SecretGraceHours);

            var stored = await _endpoints.TryReplaceAsync(
                existing with
                {
                    Secret = await _protector.ProtectAsync(SecretIdentity(organization, project, id, version), protection, secret, null, cancellationToken),
                    SecretVersion = version,
                    PreviousSecret = grace > TimeSpan.Zero
                        ? new WebhookPreviousSecret { Value = existing.Secret, Version = existing.SecretVersion, ValidUntil = now + grace }
                        : null,
                    Protection = protection,
                    Modified = AuditStamp.Of(actor, now),
                },
                cancellationToken);

            if (stored is null)
            {
                continue;
            }

            _logger.LogInformation(
                "The signing secret of webhook {WebhookId} of {Organization}/{Project} rotated to version {SecretVersion}",
                id,
                organization,
                project,
                version);
            await RecordStandardKeyAsync(organization, project, protection, policy, cancellationToken);
            return new WebhookWithSecret(ToModel(stored), secret);
        }

        throw Busy(id);
    }

    // Deletes the webhook and the cursors of its deliveries; 404 WebhookNotFound when it does not exist.
    public async Task DeleteAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        if (!IsValidId(id) || !await _endpoints.DeleteAsync(organization, project, id, cancellationToken))
        {
            throw NotFound(id);
        }

        _logger.LogInformation("Webhook {WebhookId} of {Organization}/{Project} deleted", id, organization, project);
    }

    // The URL in plain text, for a delivery only: never log it or show it.
    public Task<string> GetUrlAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return _protector.UnprotectAsync(UrlIdentity(endpoint.Organization, endpoint.Project, endpoint.Id, endpoint.UrlVersion), endpoint.Url, cancellationToken);
    }

    // The HMAC-SHA256 keys that sign a delivery now: the current secret's first, then the previous secret's while its
    // grace lasts.
    public async Task<IReadOnlyList<byte[]>> GetSigningKeysAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var keys = new List<byte[]>(2)
        {
            await GetKeyAsync(endpoint, endpoint.Secret, endpoint.SecretVersion, cancellationToken),
        };

        if (endpoint.PreviousSecret is { } previous && previous.ValidUntil > _timeProvider.GetUtcNow())
        {
            keys.Add(await GetKeyAsync(endpoint, previous.Value, previous.Version, cancellationToken));
        }

        return keys;
    }

    private static NotFoundException NotFound(string id)
    {
        return new NotFoundException($"The webhook '{id}' does not exist.", ErrorCodes.WebhookNotFound);
    }

    private static ConflictException Busy(string id)
    {
        return new ConflictException($"The webhook '{id}' was changed concurrently {MaxWriteAttempts} times; reload and retry.");
    }

    // Everything a user's write sets; the state of the deliveries moves only with Enabled.
    private static bool IsUnchanged(WebhookEndpoint existing, WebhookEndpoint next)
    {
        return existing.UrlVersion == next.UrlVersion
               && string.Equals(existing.Description, next.Description, StringComparison.Ordinal)
               && existing.Views.SequenceEqual(next.Views, StringComparer.Ordinal)
               && existing.Types.SequenceEqual(next.Types, StringComparer.Ordinal)
               && existing.IncludeActor == next.IncludeActor
               && existing.Enabled == next.Enabled
               && existing.FailedDeliveries == next.FailedDeliveries
               && string.Equals(existing.DisabledReason, next.DisabledReason, StringComparison.Ordinal);
    }

    private async Task<byte[]> GetKeyAsync(WebhookEndpoint endpoint, StoredValue value, ulong version, CancellationToken cancellationToken)
    {
        var secret = await _protector.UnprotectAsync(SecretIdentity(endpoint.Organization, endpoint.Project, endpoint.Id, version), value, cancellationToken);

        return WebhookSecrets.TryGetKey(secret, out var key)
            ? key
            : throw new KeyValueIntegrityException($"The signing secret version {version} of webhook {endpoint.Id} is not a {WebhookSecrets.Prefix} secret.");
    }

    // The first Standard secret of a project records its Standard key in the policy, as the first Standard key/value does.
    // The webhook is stored already, so a failure only logs; the next Standard write tries again.
    private async Task RecordStandardKeyAsync(
        string organization,
        string project,
        KeyValueProtection protection,
        KeyValuePolicy policy,
        CancellationToken cancellationToken)
    {
        if (protection != KeyValueProtection.Standard || policy.Standard is not null || _maintenance is null)
        {
            return;
        }

        try
        {
            await _maintenance.RecordStandardKeyAsync(organization, project, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Could not record the Standard key of {Organization}.{Project} in its policy", organization, project);
        }
    }
}
