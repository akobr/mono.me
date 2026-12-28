# Let a Person Allow an AI App to Write in a Project through the MCP Server

Linear: [424-335](https://linear.app/424fun/issue/424-335/let-a-person-allow-an-ai-app-to-write-in-a-project-through-the-mcp). Written against `main` at `10ff91575`. No code is changed by this document.

A **write consent** says: "this app may write in this project for me, until this time". The person gives it in the admin UI, sees it there and takes it back there.

## Problem

1. **An AI app can only read in production.** Every client app outside `mcpTrustedClientIds` gets `ReadOnly` and `NoSecretReveal`. Small teams that build with AI are the first people we want, and their assistant can't write one annotation.
2. **The operator's trust list can't help local assistants.** The runbook trusts only an app whose published document lists `https` redirects and no loopback one. Claude Code and VS Code have loopback redirects. An app that registers itself gets a random id with every registration, so there is nothing to put on a list.
3. **Trust is for everybody at once.** A trusted app may write for every person in every project where the role allows it. Nobody can say "only here, only for me, only today".

### The quick win of the issue is already in place

The issue asks first whether the Claude web app can be trusted with the runbook's "Trust a client". It can, and it is: `parameters/prod.bicepparam:152-154` lists `https://claude.ai/oauth/mcp-oauth-client-metadata` since `eea184cfb` (21 December 2026). Five documents still say that the list is empty; this change corrects them. This document is about all the other apps.

## Current State

Paths are relative to `src/Platform/Storyteller` unless they start with `src/` or `docs/`.

- **Restrictions.** `Backend.Core/src/Accessing/ActorRestrictions.cs:9-16` is a closed list of two: `NoSecretReveal` and `ReadOnly`. An unknown name in a setting stops the API's start (`TokenExchangeOptionsValidator.cs:290-306`), an unknown name in a token refuses the token (`StorytellerTokenValidator.cs:183-209`).
- **What a token enforces.** The restrictions of the token plus those the actor has now for its client (`StorytellerTokenValidator.cs:364`). Tightening works at once, loosening waits for a new token (10 minutes by default).
- **The gate.** `Api.Functions/src/Security/ActorRestrictionMiddleware.cs` refuses under `ReadOnly` every method other than `GET`, `HEAD` and `OPTIONS`, except the functions of `ReadOnlyOperations`. It is the only code of the API that reads `ReadOnly`, and it reads no storage and no route value.
- **The app's identity is its client id**, `Delegation.ClientId`: 1 to 256 printable ASCII characters, often a URL. It can be missing. The API stores no app names, because an app names itself.
- **Who issues the tokens in production.** The WorkOS API signs the API's bearer tokens; the AuthKit domain signs the tokens of the MCP server and is listed under `AdditionalIssuers`, which only the exchange accepts. So a token of a self-registered app is no bearer token of the API today. With `authKitCustomDomain = true` both have one issuer, and only `aud` keeps them apart. [424-313](https://linear.app/424fun/issue/424-313) closes that gap; it is open.
- **The audit.** Every stamp of a write through an actor carries `Via` (the actor, `mcp`) and `ViaClient` (the client id). Some writes take no actor or record nobody: `DeleteTemplate`, the three schema deletes, and `RestoreKeyValues` for a public pair.
- **What can be undone.** Configurations, templates and schemas have versions. A deleted annotation can be restored. An overwritten annotation has no versions: its audit keeps the old simple values, cut when they are long, but not an old description, object or list. Writing a deleted key again creates it anew, and the deleted one is gone. An old version of a public pair is kept for 365 days by default.
- **Bindings run for the reader.** A configuration can hold bindings: a string that starts with `@` (`@secret(...)`), or an object with `$binding` (JSON-e, JSON logic) whose result is walked again for more bindings. They are evaluated with the rights of whoever reads the resolved configuration, not of whoever wrote it.
- **`EnsureNoActor`** (`HttpRequestDataExtensions.cs:410`) refuses every call through an actor, with one fixed message about deleting.
- **The MCP server** shows and calls only read-only tools under `ReadOnly` (`Mcp/src/Tools/ToolListFilter.cs`, `StorytellerCallFilter.cs:100-105`). It is stateless, so it can't tell a client that the list of tools changed. It doesn't know the address of the admin UI.

## Proposed Changes

### 1. A third restriction: `ReadOnlyWithoutConsent`

`ActorRestrictions.ReadOnlyWithoutConsent`: the token may change nothing, except what a write consent of the person allows for its client in the project of the request.

- An operator names it in `UntrustedClientRestrictions` in place of `ReadOnly`. That is the switch of the whole feature.
- **`ReadOnly` wins** when both are there. So a token from before the switch stays read-only until it ends, and putting `ReadOnly` back turns every consent off with the next start of the API.
- Checks at the start (`TokenExchangeOptionsValidator`):
  1. It needs `NoSecretReveal` in the same effective set. An app nobody vetted never gets to write and to read secrets. This can fail only with `AllowSecrets`.
  2. **It needs AuthKit.** The admin UI, the only place to give a consent, signs people in only with AuthKit. With another provider the start fails.
  3. **It needs an issuer of its own for the apps.** Outside Development the start fails unless `Auth:AuthKit:AuthKitDomain` is set and is one of `AdditionalIssuers`. Else an app's token could pass as a direct call and approve its own consent (section 9). 424-313 replaces this rule when it is done.
- `TokenExchangeActorNotice` warns when both `ReadOnly` and the new value are in effect for an actor, because the consents then do nothing.
- `GET v1/auth/configuration` says whether this deployment offers consents, so the admin UI shows nothing about them where they do nothing.

### 2. How it works for the person

1. The person asks the assistant to change something. The write is refused with `403 WriteConsentRequired`.
2. The assistant calls the new tool `request_write_access` with the organization and the project. The API stores a request for 15 minutes and answers a short code, such as `482-915-037`. The tool gives the assistant the code and a link to the admin UI.
3. The person opens the link, signs in if needed, and sees the app's id, the project, what the app may and may not do, and the code. They choose how long it lasts and press **Allow**. A sign-in that is not recent is asked for again.
4. The assistant repeats the write. No new token is needed.
5. The consent ends at its time, or when the person revokes it on the account page.

The code answers the question "which app is this?". A client id is often a random string, and a name would be the app's own claim. The person sees the code in the conversation with the app and again in the admin UI. The code is **not a secret**: only the account the app acts for can use it, in a direct call, after a recent sign-in.

It is three groups of digits on purpose. `XXXX-XXXX` with letters is what AuthKit shows when `sform` signs in a device. Entering such a code there gives full access, not a consent. The tool, the approval page and the docs say that a consent is given only at the address of the admin UI, and that a page which asks to sign in a device gives far more.

### 3. The API

`Api.Functions/src/V1/WriteConsentsHttp.cs`, tag `Access`:

| Function | Route | Caller |
| --- | --- | --- |
| `RequestWriteConsent` | `POST v1/access/account/write-consents` | only through an actor under the new restriction |
| `GetWriteConsents` | `GET v1/access/account/write-consents` | the person, direct |
| `RevokeWriteConsent` | `DELETE v1/access/account/write-consents/{id}` | the person, direct |
| `FindWriteConsentRequest` | `POST v1/access/write-consents/lookup` | the person, direct |
| `ApproveWriteConsent` | `POST v1/access/write-consents/approve` | the person, direct, recent sign-in |

- **Request.** Body `{ Organization, Project }`. The person needs the Contributor role there, or the app is told at once that no consent would help. A token without a client id is refused with `403 ActorRestricted`: a consent is for one app. A direct call and an actor without the restriction are refused with `409 Conflict`: there is nothing to ask for. Asking again while a request waits answers the same code and starts its 15 minutes again, so an assistant that asks twice doesn't break the link the person has. **While a consent holds, the answer is that consent and no code** (`{ Consent }` in place of `{ Request }`). To get a longer one, the person revokes it and the app asks again.
- **Lookup.** Body `{ Code }`. Answers the project, the actor, the client id and the times. An unknown, expired or used code, and a code of another account, all answer the same `404 WriteConsentRequestNotFound`.
- **Approve.** Body `{ Code, ExpiresInHours }`, 1 to 168 hours (7 days), 24 when missing. Order: a user, no actor, the body, the code (404), the Contributor role and the deleted-target gate, the recent sign-in, the write.
- **List.** Every consent of the account that has not ended. It has no filter on the project, so a person who lost the role still sees and revokes it.
- **Revoke.** `204`, or `404` when there is none. It needs no recent sign-in, because it only takes access away.
- The code travels in bodies only, never in a path of the API. The link of the admin UI has it in its query, which our telemetry drops.
- `EnsureNoActor` takes a message. `ActorRefusedOperations` becomes a map from the function to its message, and approve, revoke and lookup join it. So every actor gets `403 ActorRestricted` there. The list is a `GET`, which the middleware lets through; its handler refuses every actor itself.
- New error codes:
  - `403 WriteConsentRequired`: a consent would allow this. The app asks for one.
  - `403 WriteConsentNotEnough`: no consent allows this. The person does it themselves.
  - `404 WriteConsentRequestNotFound`.

### 4. What a consent allows

An explicit list of functions, `WriteConsentOperations.All`. A new route is refused until somebody adds it.

| Allowed | Why |
| --- | --- |
| `SetAnnotation`, `PatchAnnotation`, `SetAnnotations`, `SetAnnotationsSimple`, `DeleteAnnotation`, `RestoreAnnotations` | content; a delete can be restored; an overwrite only in part (section 9) |
| `SetConfiguration`, `PatchConfiguration`, `DeleteConfiguration`, `RestoreConfigurationVersion` | content with versions |
| `SetConfigurationSchema`, `SetAnnotationSchema`, `SetDescendantTypeSchema` and the three schema restores | content with versions |
| `SetTemplate`, `PatchTemplate`, `RestoreTemplateVersion` | content with versions |
| `SetKeyValue`, `DeleteKeyValue` without `permanent=true` | public pairs, with versions for a year; see below |

| Not allowed | Why |
| --- | --- |
| `PurgeAnnotation`, `PurgeKeyValues`, `DeleteKeyValue` with `permanent=true` | permanent |
| `DeleteTemplate`, `DeleteConfigurationSchema`, `DeleteAnnotationSchema`, `DeleteDescendantTypeSchema`, `RestoreKeyValues` | they record nobody, so the audit couldn't name the app; a follow-up |
| `ImportKeyValues`, `StartViewImport`, `StartViewExport` | one call can replace a whole view, and a job runs on after a revoke |
| `ProtectKeyValues`, the key/value policy, recipients and keys | decisions about secrets |
| machines, federation, certificates, project settings, views | credentials and structure |
| members, invitations, grants, access points, agreements, the exhibition | access |

Three more limits hold for a write that passed by a consent. `WriteConsentScope`, an ambient value of the request that the middleware sets around the handler, tells the services about it.

1. **No secret pair.** `NoSecretReveal` stops an actor only from reading secrets; a trusted app may write them. An app with a consent may not: `GetSecretRightsAsync` withholds the write right too.
2. **No new binding.** An app could add `@secret(db/password)` to a configuration under a public-looking name, or an envelope that reveals a secret bit by bit in what a privileged reader does. So a write of a configuration or a template is refused when the new document holds a binding that isn't already at the same path of the stored one. An object with a `$binding`, a `$definition` or a `$context` counts as one binding: a document is merged over its ancestors', so a `$definition` alone would change an envelope that stands higher. `@public(...)` of a literal key is allowed: it reads no secret. The same goes for a patch and for the restore of a version. An annotation's `Values` and the value of a public pair may not contain a string that starts with `@`, because an existing envelope could emit it.
3. **No re-creation of a deleted key.** The write of an annotation whose key, or whose ancestor's key, is deleted is refused: "restore it first". Else the deleted one would be gone for good.

The first two answer `403 WriteConsentNotEnough`, the third `409 AnnotationDeleted`.

The consent covers every view of the project.

### 5. The check

`ActorRestrictionMiddleware`, for a request the read rule refuses, under `ReadOnlyWithoutConsent` and not `ReadOnly`:

1. `RequestWriteConsent` passes.
2. A function of `ActorRefusedOperations` is refused with `ActorRestricted`.
3. A token without a client id is refused with `ActorReadOnly`: nothing can be allowed for it. A function outside `WriteConsentOperations`, or a permanent delete, is refused with `WriteConsentNotEnough`.
4. For a function inside it, the organization and the project come from the route. They count only when the route of the function has both parameters (`RouteNames.Of`), because the binding data also holds query values of the same name.
5. The consent of (account, actor, client, `organization.project`) is read from Cosmos DB, without a cache. The request passes when it exists, has not ended, and was given for the project that exists now. Otherwise `403 WriteConsentRequired`.
6. The handler runs inside `WriteConsentScope`.

An error of the storage fails the request; it never lets a write through. The role check, the deleted-target gate and everything after them run as for every other request. So **the person's role still decides everything**: a consent only lifts the read-only rule.

"A revoked consent stops writes within minutes" is met by the read without a cache: normally with the next request.

The OpenAPI document says in the `403` answer of each function of the list that an app may need a consent.

### 6. The storage

Two documents in the container `core`, partition `access`, next to the invitations:

| | Id | Content | `ttl` |
| --- | --- | --- | --- |
| Request | `wcr.{sha256}` | account, actor, client id, access point key, the code, times | until it ends |
| Consent | `wcn.{sha256}` | account, actor, client id, access point key, the project's `Instance` and `CreatedAt`, times | until it ends |

- The hash is over account, actor, client id and key, joined by line breaks. A client id can be a URL, which is no valid document id. One tuple has one request and one consent, so an app can't fill the partition.
- `ExpiresAt` is compared in code; `ttl` only cleans up.
- `Instance` and `CreatedAt` tie the consent to the project. A project that is purged and created again under the same name doesn't get the old consents.
- Approving is one batch: delete the request with its ETag, write the consent, write the audit record. So a code works once.
- The purge of a project or an organization removes both kinds (`DeletionWorker.Stages.cs`, the invitations stage).
- A member who is removed keeps the consent document. It does nothing, because the role check refuses the writes. It works again if the person is added back before it ends; 7 days is the longest.

### 7. The audit

- `AccessAuditAction` gets `WriteConsentGiven` and `WriteConsentRevoked`, `AccessAuditTargetKind` gets `ClientApp`. The actor of the record is the person, the target is the client id, the value holds the actor (`mcp`) and the end. A renewed consent records the old and the new value.
- The writes need nothing new: every stamp names the person, `Via` and `ViaClient`.
- The admin UI shows `Via` only in the access audit. In the history of an annotation and in the versions, a write through an app looks like the person's own. `AuditActorLink` gets a "via mcp" with the client id in its title, so every history shows it.

### 8. The MCP server and the admin UI

**MCP server**

- New tool `request_write_access(organization, project)`, not read-only, not destructive, idempotent. It answers the code, its end, the project, the client id and `ApproveUrl`, with a sentence for the assistant: show the link and the code, wait for the person, then repeat the change. **Only the person opens the link and presses Allow**; the text forbids an assistant that can drive the browser to do it. While a consent holds, it answers "already allowed until …, make the change".
- New optional setting `Mcp:AdminUiUrl`. Without it the tool answers the code alone and says where to enter it. It must be optional: the image is deployed without `main.bicep`, and a required setting would stop the new image.
- Under the new restriction the server lists the read-only tools, the tools a consent can cover and `request_write_access`. It lists them before a consent exists, since it can't announce a changed list. Every other write tool stays hidden and is refused in the server. `request_write_access` is hidden from an app that may write and from one that may only read.
- `WriteConsentRequired` and `WriteConsentNotEnough` get a text each for the assistant, and the instructions of the server a line about both.

**Admin UI**

- `/account/ai-apps` (`account.ai-apps.vue`): the approval page. With `?code=` it looks the request up, without one it offers a field. It shows the app's id, the project with the person's role, the code to compare, what the app may and may not do, what can't be undone, and the choice 1 hour, 8 hours, 1 day (chosen), 7 days. It says that the consent covers every conversation with this app on every computer. A new sign-in reloads the page, so the choice waits in `sessionStorage`, never in the address: a link must not choose for the person. A code that isn't found names the signed-in account, because another account is the usual cause. After **Allow** the page leaves the address with the code.
- `/account`: the card "AI apps" lists the consents with the project, the app's id, the end and **Revoke**. It also says that apps the operator trusts are not listed and may write wherever the role allows it.
- Where the deployment doesn't offer consents, the card is hidden and the page says so.

### 9. Security review

| Risk | Mitigation |
| --- | --- |
| An app approves its own consent with its token | Approve, lookup, list and revoke refuse every token that acts through an actor. An app's own token is no bearer token of the API, because its issuer differs; the start check and a check in `main.bicep` refuse the restriction in a deployment where the issuers are the same. Approving needs a recent sign-in |
| An app shows the code of a device sign-in in place of its own, and gets full access | The two look different. The tool, the page and the docs name the only address where a consent is given |
| The person approves the wrong app | The person approves a code, not a name. Requests are not listed anywhere, so an app can't place one in front of the person and wait |
| An app sends its code to somebody else | A code works only for the account whose token asked for it |
| The consent reaches another project | The organization and the project come from the route, only for functions whose route has both. No allowed function takes a project from its body; the handlers overwrite what a body says |
| A new write route is open by mistake | The list names what is allowed; a test walks every function of the API |
| The app reads a secret | `NoSecretReveal` is enforced as before, and the start check demands it. Writes answer no secret value |
| The app makes somebody else reveal a secret, by a binding it writes | A write under a consent adds no binding (section 4). Existing ones stay where they are |
| The app breaks a secret | The write right for secret pairs is withheld from a request that passed by a consent |
| A revoked consent keeps working | No cache. A write that runs at that moment ends; no job of a consent runs on |
| An old consent works in a new project of the same name | It is tied to the project's `Instance` and creation time, and the purge removes it |
| The operator wants it off | `ReadOnly` in place of the value, or the client id in `mcpDeniedClientIds` |
| An older build with the new setting | It doesn't start. So the build goes first and the setting later, and before a rollback the setting goes back. The runbook says both |
| The middleware is missing the new value | A token with only the new value would write freely. The value and its check ship in one commit, and the walk over all functions covers the new value too |

Accepted:

- **A local app can use another app's id.** Any process of the person's computer can present the client id of Claude Code, and the person's own sign-in completes it. Such a process could as well take the browser's session. That is why the operator doesn't trust these apps for everybody; one person may trust one for one project.
- **An assistant can be tricked.** Text it reads may tell it to write something the person didn't want. The end of the consent, the versions, the restores and the audit limit the damage; they don't prevent it. The approval page says that the app can change what running systems read.
- **An assistant that drives the person's browser can press Allow itself.** It acts as the person there and could make every change without a consent too. The tool tells it not to; nothing can force it.
- **Two changes can't be undone.** The old description, objects and lists of an overwritten annotation are gone, and a public pair keeps old versions for a year only. The approval page says it.
- **A configuration decides where a secret goes.** A person with the Contributor role can point a machine to another address, and the machine then sends its secret there. An app with a consent can do it too, by a plain value next to a binding that is already there. An existing envelope can also be steered by the plain values it reads. A platform that stores configuration can't tell a good address from a bad one.

### 10. Deployment

- `main.bicep` and `modules/functions.bicep` accept the new value. `main.bicep` stops with `fail()` when it is combined with `authKitCustomDomain`. `modules/mcp.bicep` sets `Mcp__AdminUiUrl`.
- **`prod.bicepparam` keeps `ReadOnly` and `NoSecretReveal`.** The switch is a change of its own, after the new build runs in production: the API, then the admin UI and the MCP server, then the setting.
- The runbook gets the section "Let people allow an app to write": what to check before (also which client id Claude Code presents), the change, how to verify it with a real client, how to turn it off, and the rule for a rollback. It says that people reconnect their app after the switch, and that a consent given before the feature was turned off works again when it is turned on, until its end.

### 11. Documentation

`authentication.md`, `access.md`, `access-audit.md`, `audit-stamps.md`, `annotation-lifecycle.md`, `mcp.md`, `development.md`; in `docs/Platform/Deployment` the two runbooks, `decisions.md` and the cookbook; the README files of the deployment, the admin UI and the TypeScript SDK; `CLAUDE.md`; on 42for.net only the two sentences about the Claude web app. The texts about the feature on 42for.net go with the switch, because until then nobody can use it; the runbook lists them.

### 12. Tests and local development

- **Lists that must grow with the routes**: the tenant routes, the deleted-target gate, the OpenAPI export, the actor walks, the error codes of the admin UI.
- **The walk over every function** runs for both read-only restrictions: every function that writes is in exactly one of the lists.
- **Bindings**: unit tests for the comparison, and Cosmos DB tests for each of the six writes, so a new write that forgets the guard fails.
- **The mock API of the admin UI** gets hand-written handlers with consents in both data sets and a request with a known code, so the flow works in `npm run dev:mock`.
- **Locally** the MCP server knows the admin UI (`Mcp:AdminUiUrl` in `appsettings.Development.json`). `development.md` lists the user secrets that turn the feature on and walks through it.

## Decisions

| | Decision | Why |
| --- | --- | --- |
| D1 | A consent belongs to the exact client id. An app that registers again needs a new consent | Nothing else identifies an app. A name is the app's own claim, and a redirect to `localhost` is the same for all of them. The cost is one more approval after a new connection; an app that signs in with its published id keeps its consent |
| D2 | A code instead of a list of waiting requests | The person can connect it with the conversation. A list invites a click on something nobody asked for |
| D3 | One approval per project, not per organization | The issue asks for it, and it keeps the reach small |
| D4 | The person chooses the time: 1 hour to 7 days, 1 day as the default | CodeRabbit's plan has a fixed 24 hours. A person who works a week with an assistant would approve each day and stop reading what they approve. A month is longer than anybody remembers what they allowed |
| D5 | No cache, and no write to the consent with each use | CodeRabbit's plan replaces the consent's document with every write to catch a revoke in the same moment. One uncached read already meets "within minutes" |
| D6 | More than the two tools of the issue, but nothing permanent, and only what is recorded | An assistant that may set a configuration but not the schema or the public pair next to it is of little use. The issue excludes access, machines, policies and permanent deletes |
| D7 | No secret writes under a consent | "Secrets stay hidden" doesn't demand it. But an app nobody vetted should not be able to break a credential it can't read |
| D8 | A start check in place of 424-313 | Production has two issuers, so the gap is closed there today. The check keeps the feature out of a deployment where it is open |
| D9 | The consent is not in the token | A revoke must work before the token ends, and an approval must work without a new token |
| D10 | Constants, no settings, for 15 minutes, 24 hours and 7 days | Nobody has asked for other values. The restriction is the operator's switch |
| D11 | No new bindings under a consent, instead of evaluating them with fewer rights | A binding runs for the reader, long after the write. The document doesn't say who added which line, so only the write can decide |
| D12 | `WriteConsentScope` is ambient, not a parameter | `KeyValueCallerContext` does the same. The six writes, the annotation service and the secret rights need one fact about the request; a parameter would change every interface and could be forgotten |

## Out of Scope

- [424-313](https://linear.app/424fun/issue/424-313), the check of the client id of direct tokens.
- A consent that lets an app only propose a change ([424-341](https://linear.app/424fun/issue/424-341)).
- An administrator who sees or revokes the consents of members. The audit shows them; removing the member or the role stops the writes.
- An actor on the template and schema deletes and on the restore of a pair, and with it their place in the list.
- `sform` commands for consents, and "via" in the output of `sform`.
- The switch in production.

## Phases

1. The restriction with its checks, the operations list, the middleware and the limits of section 4; the store with audit and purge; the routes.
2. The OpenAPI document and both SDKs.
3. The MCP server.
4. The admin UI.
5. The deployment templates and the documentation.
