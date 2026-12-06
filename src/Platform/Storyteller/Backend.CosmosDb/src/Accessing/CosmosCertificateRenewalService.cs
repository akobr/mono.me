using System;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// Renews the certificate of a machine on its document, the one document that the sign-in reads
// (CosmosClientCertificateStore), in one batch with the access audit record.
public class CosmosCertificateRenewalService : ICertificateRenewalService
{
    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly IClientCertificateAuthority _authority;
    private readonly IOptions<MachineAuthenticationOptions> _options;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly ILogger<CosmosCertificateRenewalService> _logger;
    private readonly AccessAuditRecords _audit;
    private readonly IDeletionStateReader _deletionState;

    public CosmosCertificateRenewalService(
        IContainerRepositoryProvider repositoryProvider,
        IClientCertificateAuthority authority,
        IOptions<MachineAuthenticationOptions> options,
        IOptions<JsonSerializerOptions> serializerOptions,
        ILogger<CosmosCertificateRenewalService> logger,
        AccessAuditRecords? audit = null,
        IDeletionStateReader? deletionState = null)
    {
        _repositoryProvider = repositoryProvider;
        _authority = authority;
        _options = options;
        _serializerOptions = serializerOptions.Value;
        _logger = logger;
        _audit = audit ?? AccessAuditRecords.Default;
        _deletionState = deletionState ?? DeletionStateReader.None;
    }

    public async Task<CertificateRenewalResult> RenewAsync(
        string organization,
        string project,
        string machineAccessId,
        string presentingThumbprint,
        AccessCaller caller)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKeyValue = $"{project}.access";
        var partitionKey = repository.Key(partitionKeyValue);

        // A machine of a deleted project, or of a project of a deleted organization, gets no new certificate: refused as an
        // unauthorized machine (401 without a body), as the gate refuses the machines of deleted targets (spec 2026-12-06,
        // sections 6 and 14), so it learns nothing of the deletion and keeps its identity for a restore. The state may
        // come from the instance's copy of up to a minute, as the machines' other checks.
        if ((await _deletionState.GetStateAsync(organization, project, allowCached: true)).IsDeleted())
        {
            _logger.LogInformation("Certificate renewal of the machine {MachineAccessId} of a deleted target {Organization}.{Project} refused", machineAccessId, organization, project);
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.Refused,
                Message = $"Machine access '{machineAccessId}' was refused.",
            };
        }

        // A concurrent write to another field (a reset of the API key) only moves the ETag, so a few retries suffice. The
        // read after the last one still decides: only a machine that could be renewed now is a conflict.
        const int maxAttempts = 3;
        IssuedCertificate? issued = null;

        for (var attempt = 1; ; attempt++)
        {
            var machine = await repository.Container.TryReadItemAsync(
                machineAccessId,
                partitionKey,
                stream => stream.DeserializeSystemTextJson<MachineAccessEntity>(_serializerOptions));

            // Also after a conflict: another instance renewed first, or the machine was deleted meanwhile.
            if (FindRefusal(machine, machineAccessId, presentingThumbprint) is { } refusal)
            {
                return refusal;
            }

            if (attempt > maxAttempts)
            {
                throw new ConflictException($"The machine access {machineAccessId} was changed concurrently; the presented certificate is still the current one, retry the renewal.");
            }

            issued ??= await IssueAsync(organization, project, machine!);
            var renewed = Renew(machine!, issued);

            // The machine and its record in one batch; the certificate leaves only after both are stored.
            using var response = await repository.Container.CreateTransactionalBatch(partitionKey)
                .ReplaceItem(machine!.Id, renewed, new TransactionalBatchItemRequestOptions { IfMatchEtag = machine.ETag })
                .CreateItem(_audit.ForProject(repository.Organization, project, partitionKeyValue, new AccessAuditChange(AccessAuditAction.MachineCertificateRenewed, caller)
                {
                    Target = AccessAuditTarget.Machine(machine.Id),
                    OldValue = AccessAuditValues.MachineCertificate(machine.CertificateThumbprint, machine.NotAfter),
                    NewValue = AccessAuditValues.MachineCertificate(renewed.CertificateThumbprint, renewed.NotAfter),
                    Detail = string.Create(CultureInfo.InvariantCulture, $"The previous certificate works until {renewed.PreviousValidUntil:O}."),
                }))
                .ExecuteAsync();

            if (response.Failed(HttpStatusCode.NotFound))
            {
                return MachineNotFound(machineAccessId);
            }

            if (response.Failed(HttpStatusCode.PreconditionFailed))
            {
                _logger.LogInformation("The machine {MachineAccessId} was changed during the renewal of its certificate, reading it again", machineAccessId);
                continue;
            }

            response.ThrowIfFailed($"Renewing the certificate of the machine access {machineAccessId}");

            _logger.LogInformation(
                "Certificate renewed for machine {MachineAccessId}: {OldThumbprint} -> {NewThumbprint}",
                machine.Id,
                machine.CertificateThumbprint,
                issued.Thumbprint);

            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.Success,
                Pkcs12 = issued.Pkcs12,
                Password = issued.Password,
                Thumbprint = issued.Thumbprint,
                LastRenewalAt = renewed.LastRenewalAt,
            };
        }
    }

    private static CertificateRenewalResult MachineNotFound(string machineAccessId) => new()
    {
        Outcome = CertificateRenewalOutcome.NotFound,
        Message = $"Machine access '{machineAccessId}' not found.",
    };

    // Why the machine as stored now cannot be renewed with the presented certificate; null when it can.
    private CertificateRenewalResult? FindRefusal(MachineAccessEntity? machine, string machineAccessId, string presentingThumbprint)
    {
        if (machine is null)
        {
            return MachineNotFound(machineAccessId);
        }

        // The presenting certificate is the previous one: already renewed.
        if (machine.PreviousThumbprint is not null
            && string.Equals(machine.PreviousThumbprint, presentingThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.AlreadyRenewed,
                LastRenewalAt = machine.LastRenewalAt,
                Message = $"The certificate for this machine access was already renewed at {machine.LastRenewalAt:O}. "
                    + "The new certificate was delivered to the first renewing instance. "
                    + "Propagation of the renewed certificate to other instances sharing this machine access "
                    + "is the responsibility of your deployment infrastructure (e.g., shared volume, secret store, orchestrator).",
            };
        }

        // The presenting certificate must be the current one.
        if (machine.CertificateThumbprint is null
            || !string.Equals(machine.CertificateThumbprint, presentingThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.NotFound,
                Message = "The presenting certificate does not match the current certificate for this machine access.",
            };
        }

        if (machine.NotAfter is null)
        {
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.NotFound,
                Message = "Machine access has no certificate expiry information.",
            };
        }

        var windowDays = _options.Value.RenewalWindowDays;
        var renewalStart = machine.NotAfter.Value.AddDays(-windowDays);

        if (DateTimeOffset.UtcNow < renewalStart)
        {
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.NotInRenewalWindow,
                Message = $"Renewal is not yet permitted. The renewal window opens at {renewalStart:O} "
                    + $"({windowDays} days before expiry at {machine.NotAfter.Value:O}).",
            };
        }

        // The machine has room for one previous certificate. A second renewal during the overlap would end the first
        // certificate early, for instances that were told it still works.
        if (DateTimeOffset.UtcNow < machine.PreviousValidUntil)
        {
            return new CertificateRenewalResult
            {
                Outcome = CertificateRenewalOutcome.NotInRenewalWindow,
                Message = $"Renewal is not yet permitted. The certificate was renewed at {machine.LastRenewalAt:O} and the previous one still works; "
                    + $"the renewal window opens when it ends at {machine.PreviousValidUntil:O}.",
            };
        }

        return null;
    }

    // A new certificate with the lifetime the machine was created with.
    private Task<IssuedCertificate> IssueAsync(string organization, string project, MachineAccessEntity machine)
    {
        var opts = _options.Value;
        var lifetimeDays = Math.Clamp(
            machine.CertificateLifetimeDays ?? opts.CertificateLifetimeDays,
            opts.MinCertificateLifetimeDays,
            opts.MaxCertificateLifetimeDays);

        return _authority.IssueCertificateAsync(organization, project, machine.Id, lifetimeDays);
    }

    // The machine with the new certificate. The replaced one works on for the overlap, never longer than its own validity,
    // nor than a third of what the new one has: the next renewal waits for the end of the overlap (see FindRefusal), and a
    // schedule of half a life must never meet a refusal, because its next run is the expiry.
    private MachineAccessEntity Renew(MachineAccessEntity machine, IssuedCertificate issued)
    {
        var now = DateTimeOffset.UtcNow;
        var overlapExpiry = now.AddDays(_options.Value.RenewalOverlapDays);
        var thirdOfTheNew = now + ((issued.NotAfter - now) / 3);

        if (thirdOfTheNew < overlapExpiry)
        {
            overlapExpiry = thirdOfTheNew;
        }

        return machine with
        {
            CertificateThumbprint = issued.Thumbprint,
            PreviousThumbprint = machine.CertificateThumbprint,
            PreviousValidUntil = machine.NotAfter < overlapExpiry ? machine.NotAfter : overlapExpiry,
            CertificateSerialNumber = issued.SerialNumber,
            NotBefore = issued.NotBefore,
            NotAfter = issued.NotAfter,
            LastRenewalAt = now,
        };
    }
}
