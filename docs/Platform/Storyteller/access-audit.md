# Access Audit

Every change of who can access what writes an **access audit record**: who changed it (an [`AuditActor`](audit-stamps.md#the-actor), with `Via` when an [actor](access.md#actors) such as the MCP server acted for the person, and `ViaClient`, the client app the person used with it), when, what, on which organization or project, to whom, the value before and after, and the correlation id of the request. The record is written in the same Cosmos DB transaction as the change, and nothing updates or deletes it; it expires after the retention. The design and its alternatives are in [the spec](specs/2026-11-15%20Append-Only%20Access%20Audit%20Trail.md).

## What is recorded

| Action | Change | Target | Old → new value |
| --- | --- | --- | --- |
| `MemberGranted` | `POST v1/access/grant`, also when it raises a role | the account | the role before (none for a new member) → the role |
| `MemberRevoked` | `POST v1/access/revoke` | the account | the role → none |
| `MemberRoleChanged` | `PUT v1/access/points/{key}/members/{accountId}` | the account | the role before → the role |
| `MemberRemoved` | `DELETE v1/access/points/{key}/members/{accountId}`; leaving is actor = target | the account | the role → none |
| `MemberJoined` | accepting an invitation (`Detail`: the invitation and who sent it); the invitee is the actor | the account | the role before → the role |
| `AccessPointCreated` | a new organization or project (`POST v1/access/points`, `POST v1/access/account` with a project, DbCreator); creating the first project of a new organization creates two access points and records two | the owner | → `Owner` (`Detail`: the description of a project, or the [type](access.md#the-type-of-an-organization) of an organization, such as `Type: Personal`) |
| `AccessPointUpdated` | `PUT v1/access/points/{key}` | | the description before → after |
| `OrganizationTypeChanged` | `PUT v1/access/points/{key}/type`, and `2sInitDb organization type` as `System` (`Detail`: `By the operator of the platform.`) | the account a personal organization belongs to, when the operator makes it personal | `Personal` or `Commercial` before → after |
| `MachineCreated` | `POST …/access/machines` | the machine | → kind, scopes, annotation restriction, shared certificate, thumbprint |
| `MachineReset` | `PUT …/access/machines/{id}` | the machine | → the kind (`Detail`: the API key or the client secret was replaced) |
| `MachineCertificateRenewed` | `POST …/access/machines/{id}/certificate/renew`; the machine itself is the actor | the machine | `CertificateThumbprint` and `CertificateNotAfter` before → after (`Detail`: until when the previous certificate works) |
| `MachineDeleted` | `DELETE …/access/machines/{id}` | the machine | the kind, scopes, … → none |
| `MachineFederationRulesChanged` | `PUT …/access/machines/{id}/federation-rules` | the machine | the rules before → after |
| `MachineAuthenticationPolicyChanged` | `PUT v1/access/points/{key}/machine-authentication` | | the policy before → after |
| `KeyValuePolicyChanged` | the key/value policy of a project: its levels, default level, the machines that get secrets, HSM backend and rotation interval, customer key, and recipients | | the access view before → after |
| `FederatedIssuerCreated`, `FederatedIssuerUpdated`, `FederatedIssuerDeleted` | `PUT` and `DELETE …/access/issuers/{name}` | the issuer | issuer, key source, JWKS URI, number of JWKS keys and a thumbprint of the key set (its members by name, so a reordered set is the same), lifetime, required claims, description |
| `SharedCertificateIssued`, `SharedCertificateRevoked` | `POST` and `DELETE …/access/certificates[/{thumbprint}]` | the certificate (thumbprint, label) | label, not before, not after, revoked |
| `AccessPointDeleted` | `DELETE v1/access/points/{key}` ([Deletion](access.md#deletion)) | | → the deletion id, `PurgeAfter` and, for an organization, every project it removes (`Detail`: "Restorable until …") |
| `AccessPointRestored` | `POST v1/access/points/{key}/restore` | | the deletion id and `PurgeAfter` → none |
| `AccessPointPurged` | the end of the purge; the actor is who asked for it ("Delete now"), or `System` | | → the report of the purge: what it removed, per kind (`Detail`: "purged after the restore window" or "purged at once") |
| `ViewDeleted`, `ViewRestored`, `ViewPurged` | the same for a view (`DELETE`, `POST …/restore` of `v1/{organization}/{project}/views/{view}`, and its purge), on the project's trail | the view (its name) | as for an access point |
| `WriteConsentGiven` | `POST v1/access/write-consents/approve` ([Write consents](access.md#write-consents)), on the project's trail; the person is the actor | the client app (`ClientApp`: its client id) | an earlier consent of the same app that still held (none without one) → `Actor`, the actor the app works through, such as `mcp`, and `ExpiresAt`, the end of the consent |
| `WriteConsentRevoked` | `DELETE v1/access/account/write-consents/{id}`, on the project's trail | the client app | `Actor` and `ExpiresAt` of the revoked consent → none |

A change that changes nothing records nothing, as a membership that is already what the request asks for: a grant of a role the account has or exceeds, the same role set again, the same description, type, policy, rules or issuer saved again, a certificate revoked twice. The key/value policy is compared on its **access view** only (`AccessAuditValues.KeyValuePolicy`, the allowed levels as a set): key versions, key health, verifications, rotations and rewrap progress are not access changes, so the maintenance runs record nothing here; the [key/value audit](key-values.md#audit-trail) keeps recording them.

DbCreator records as `System`: the access points its base seeding creates or changes (each membership is one batch of the access point, the account and the record; a role only the access point still holds is repaired on the account and recorded), the projects and owners its [data sets](data-sets.md) create, and the type of an organization that the operator sets with [`organization type`](data-sets.md#organization-type).

Not recorded: registering an account without a project (it gives no access), and invitations (an invitation keeps its sender and status, and its acceptance is the `MemberJoined` record). Nor are the request for a write consent, the lookup of its code and the end of a consent at its time: `ExpiresAt` of the `WriteConsentGiven` record names that time. A renewal gives a machine no new right, but it puts a new credential into the world, so it is recorded: the trail names every certificate that could sign in as the machine, and from when.

**Never stored**: an API key, a client secret, a certificate or its password, a hash, the stored mask of a key (it keeps the first characters of a client secret), a JWKS key (only how many, and a thumbprint of the set, so a key replaced by another is a change) and a recipient's public key (only its id, name, state and a thumbprint of the key). A value longer than 4,000 characters is cut and ends with `… (truncated, sha256 <16 hex digits>)`, so a full copy can still be matched.

## Where the records are, and why the change and its record are atomic

A record lives in the partition of the change it records, and is the last item of the same `TransactionalBatch`. A failed batch stores neither, and there is no write path for a record alone.

| Changes | Partition |
| --- | --- |
| memberships, access points, the type of an organization, both policies of a project, write consents, DbCreator's seeding, the delete, restore and purge of an organization, a project or a view | `core`, partition `access`, next to the accounts and the access points |
| machines, shared certificates | `organizations`, (organization, `{project}.access`), next to the machines |
| trusted issuers | `organizations`, (organization, `{project}.federation`), next to the issuers |

A view has no access point of its own: the records of its deletion are on its project's trail (`AccessPointKey` the project's key, the target kind `View`), in the batch that writes its tombstone on the project's access point.

**The purge keeps the records.** The purge of a deleted organization, project or view removes every item of the target but its access audit records (`aca.*`, told by their shape, not by the id alone): those in `core` and those of `{project}.access` and `{project}.federation` stay, the `MachineDeleted` records of the machines the purge deletes included, until their `ttl` runs out. They are the evidence of the deleted target. The API no longer reads them once the target is gone; the operator still can, in Cosmos DB.

The record's `id` is `aca.{yyyyMMddHHmmssfffffff}.{guid}`, so the order of the ids is the order of the times. It carries `Organization`, `Project` (none for an organization) and `AccessPointKey`, and a `ttl`.

- **Memberships** replace the access point and the account in one batch (see [access.md](access.md)); the record is its third item.
- **Creating an organization or a project** writes the access points, the owner's account (created, or replaced with its ETag) and their records in one batch, so a failure leaves nothing half created; a concurrent creation answers `409`.
- **The type of an organization** is replaced with the ETag of its access point, in one batch with the record. A concurrent change makes it read the organization and decide again. The operator's change to `Personal` also replaces the account in that batch, with the name of its personal organization.
- **A machine's reset**: for the kinds with an API key, the change is the new hash, which `CosmosMergedApiKeyHashStore` patches several layers below the access service. The access service opens the record of the reset as a pending, ambient record (`PendingAccessAudit`, like a `TransactionScope`), and the hash store patches the hash in a batch with it. For `ClientCredentials`, the identity provider replaces the secret first, outside any transaction of Storyteller; the mask is then patched in a batch with the record, and the new secret is returned only after both are stored. A failed batch answers `503` with `ErrorCode` `AccessAuditUnavailable`: the old secret no longer works and the new one never leaves, so the caller resets the machine again.
- **A machine's creation** writes the full machine and its record in one batch, after the provider made the credential (stored the API key's hash, issued the certificate, created the identity provider's application); the credential is returned only after both. A failed batch then removes the credential again, best effort, and the request fails. Nothing is returned to the caller and nothing is recorded, but something can stay behind:
  - **even when the cleanup reported no error**: the hash store wrote the API key's hash on a partial machine document before the batch, and the cleanup only clears the hash, so the partial machine stays listed (`AccessKey` `***`, `CredentialKind` `ApiKey` whatever was requested, the requested scopes; a complete `ApiKey` machine shows `2s.***`). So after a failed creation, check the project's machines (`GET …/access/machines`) and delete a partial machine you confirm is one (`DELETE …/access/machines/{id}`);
  - **when the cleanup failed too**: an API key's hash on the partial machine document (deleting the machine id removes it, as above); an application at the identity provider, removed at the identity provider.

  A certificate leaves nothing behind: only the machine document makes it valid, so one whose machine was never stored is refused, and it was never returned.
- **A machine's renewal of its certificate** replaces the machine document with its ETag, in one batch with the record; the new certificate is returned only after both are stored. When the document changed meanwhile, the renewal reads it again and decides anew (at most three times, then `409 Conflict`), so a concurrent reset of the API key is kept, a concurrent renewal answers `AlreadyRenewed`, and only a renewal that took effect is recorded.
- **A machine's delete** removes the credential first, as before, then deletes the document in a batch with the record. A delete that fails after the credential is gone leaves the machine listed, and is recorded when it is retried. A machine's own certificate has nothing to remove first: it signs in only while the machine document says so, so deleting the document revokes the certificate. No instance caches it; another instance refuses it as soon as its read sees the delete (Session consistency, normally a moment). Until the delete succeeds, a `Certificate` machine therefore still works, so repeat a failed delete; a `CertificateAndApiKey` machine that already lost its API key can no longer sign in. The shared certificate (`scr.`) of a machine with `UsesSharedCertificate` stays until it is revoked through `DELETE …/access/certificates/{thumbprint}`.
- **A trusted issuer's delete** deletes the version it read (with its ETag) and reads it again once on a concurrent change, so the record describes what was deleted.
- **The machine authentication policy** is replaced with its ETag (it used to be an upsert without one, which could lose a membership changed at the same moment) and retried once on a concurrent change.

The partitions that hold records also hold what the API lists, so the lists skip them: the machines of a project and the trusted issuers, whose count of `FederationValidation.MaxIssuersPerProject` they do not take part in. `GET …/access/machines` selects the machine documents, the ones with an `ObjectId`, so it shows no record, no `scr.` shared certificate and none of the `mcert.` certificate records of older deployments, which nothing reads any more and Cosmos DB removes by their `ttl` (see [authentication.md](authentication.md#limits-shared-by-every-kind)).

## Reading the trail

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/access/points/{key}/audit` | `Administrator` or `Owner` on the access point, users only | `AccessAuditResponse`: `Items` (`AccessAuditEntry[]`), `ContinuationToken`, `Count` |

- `{key}` is an organization: its whole trail, memberships of the organization and every project's records. `{key}` is `{organization}.{project}`: the project's records only, for the project's Owners and Administrators. The role is the exact role on the key, as for the members: an organization's Owner reads a project's records through the organization key with `?project=`.
- Filters, all optional: `project` (only that project; the organization's own records are left out; with a project key it must be that project, else `400`), `action` (an `AccessAuditAction`, any case), `target` (an account id, a machine id, an issuer's name, a certificate's thumbprint, a view's name or a client app's client id), `from` and `to` (ISO 8601, both inclusive).
- Newest first, at most 100 per page. Pass `ContinuationToken` back as `continuationToken` until it is missing. The token names the last record of the page, so the next page is the records just older than it in both partitions together: no record is skipped or repeated, and records written meanwhile appear on a new first page. The token is not tied to the filters: send the same filters with it. The ids come from the clock of the API instance that wrote them, so records written by two instances within the difference of their clocks can come in another order than they happened.
- `400` with `ErrorCode` `InvalidQuery` for a filter that does not parse, a project that is not the key's, a `from` later than `to`, and a continuation token that is not one of this trail. `403` (`AccessDenied`) for a machine and for every role below `Administrator`.
- `404 OrganizationDeleted` or `ProjectDeleted` while the organization or the project is [deleted](access.md#deletion): restore it to read its trail. After the purge nobody has a role on the key, so the trail is not readable through the API.
- **The trail starts with its access point.** The query reads only records from the `CreatedAt` of the organization's access point (and, for a project, of the project's) on. So an organization or a project created under the name of a purged one never reads its predecessor's records, which stay in the storage until they expire. Access points created before `CreatedAt` was recorded read their whole trail.
- `IAccessAuditLog.QueryAsync` (`CosmosAccessAuditLog`) runs one query per source, `core` (partition `access`, filtered on `c.Organization`) and `organizations` (the organization as the key prefix, filtered on `c.Organization`), each `TOP` one more than the page and ordered by id, and merges them. There is no update or delete route, nor a service method that changes a record.

The SDKs have it as `GetAccessAuditAsync` (`IAccessApiClient`, NSwag) and `getAccessAudit` / `useGetAccessAudit` (TypeScript). The admin UI shows the trail of an organization on its **Audit** page, with "via mcp (client …)" after the person when an actor acted for them through a client app.

A client app under `ReadOnly`, in production every app of the MCP server the deployment does not trust, changes nothing recorded here: the API refuses its writes with `403 ActorReadOnly` before anything is written, so a refused change leaves no record. An app under `ReadOnlyWithoutConsent` changes nothing recorded here either, also while a [write consent](access.md#what-a-write-consent-allows) holds: a consent covers the content of a project, never its access, and such a change answers `403 WriteConsentNotEnough`, or `403 ActorRestricted` for a delete, a restore or a purge of an organization, a project or a view. The consent itself is recorded: the person gives and revokes it in a direct call. The API's log has a warning with the actor and the client app for each such refusal (see [Restrictions of actors](authentication.md#restrictions-of-actors)).

## Retention

| Setting | Default | Meaning |
| --- | --- | --- |
| `AccessAudit:RetentionDays` | `730` (two years) | Days a record is kept; between 1 and 3650, checked on start |

Cosmos DB removes a record when its `ttl` runs out, also the records of a purged target: they outlive the purge. This needs TTL on the container: `organizations` has it, and DbCreator turns it on for `core` too (`DefaultTimeToLive = -1`, no default expiry, so only documents with a `ttl` of their own expire) when it creates the container and, for an existing one, on every start. Until DbCreator has run once after the deployment of this feature, the records in `core` do not expire; the retention can only get longer, never shorter.

**Size.** The `access` partition of `core` is one logical partition of the whole platform, and a logical partition holds at most 20 GB. A record of a membership is about 1 KB; one of a policy, an issuer or federation rules holds the value before and after, up to 4,000 characters each, so up to about 9 KB. 1,000 access changes a day for two years, mostly memberships, are about 1 GB next to the accounts and access points. An archive of the records (an export to Blob Storage with an immutability policy) is a follow-up.
