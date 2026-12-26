# Choose Which Machines Get Secrets

Linear: [424-480](https://linear.app/424fun/issue/424-480/change-behavior-behind-project-settings-of-require-mtls-for-secret), which replaces [424-333](https://linear.app/424fun/issue/424-333). It includes step 1 of [424-458](https://linear.app/424fun/issue/424-458) (the fallback to API keys).

Line numbers refer to the tree this plan was written against (`3b9233cb2`). No code is changed by this document. The coding plan of CodeRabbit on the issue is not used: it is not up to date.

## Problem

A new project gives secrets to machines only over mTLS: `KeyValuePolicy.RequireMtlsForSecretDelivery` is `true` by default. Production turns the certificate machine kinds off (`MachineAuth:DisabledCredentialKinds`). So in a new project no machine can get a secret until an Administrator turns the rule off, and nothing says so.

The rule is also too coarse. A federated machine has no long-lived secret, but it counts like an API key: a project can't say "certificates and federated machines, but no API keys".

Four smaller problems belong to it:

- **The fallback to API keys.** When the deployment turns off every kind a project enables, the project accepts API keys again. With an open default, old API keys would then also get the secrets.
- **A dropped value.** In a project without a stored policy, a value that equals the default is not saved, and the caller is told it was.
- **A gap for AI assistants.** Through an actor under `NoSecretReveal`, a person can't create a machine that reads secrets, but can turn the rule off or enable a machine kind again.
- **A wrong reason.** `mtls-required` tells a caller to present a certificate, also where that can't help.

## Current State

Paths are in `src/Platform/Storyteller` unless noted.

- **The policy**, `Abstractions.Annotations/src/Model/KeyValues/KeyValuePolicy.cs:16`, is one record for three things: the document stored on the access point, the answer of the API and the source of both SDKs. `KeyValuePolicyUpdate.cs:13` has the same member, nullable: a missing one keeps its value.
- **The default** comes from the code: `KeyValuePolicyDefaults.Create()` answers `new()` while nothing is stored (`Backend.CosmosDb/src/KeyValues/Policy/CosmosKeyValuePolicyStore.cs:55`). The first Standard secret stores the whole policy, the default included (`CosmosKeyValueMaintenanceService.RecordStandardKeyAsync`).
- **The change**, `CosmosKeyValuePolicyService.cs:103-107`, applies the member only when it differs, and `126-129` saves nothing without a change.
- **Enforcement**, `Api.Functions/src/Security/HttpRequestDataExtensions.cs:179-186`: both secret rights of a machine are withheld when the rule is on and the request has no validated certificate. The machine kinds of the project are not looked at. `FederatedMachineAccess.IsFederated(context)` already knows a federated call.
- **The refusal** is `403 MtlsRequired` for an explicit read or write (`V1/KeyValueRequests.cs:110-138`, `V1/KeyValuesHttp.cs:126, 431`), and the header `X-2S-Secrets-Withheld: mtls-required` for a resolved read. The ETag of a resolved read has a letter per reason (`ConditionalReads/ConfigurationEntityTags.cs:108-120`).
- **The fallback**, `Backend.Core/src/Accessing/MachineAuthenticationPolicies.cs:13-18`. The test `Resolve_APolicyWithOnlyTurnedOffKinds_EnablesTheDeploymentDefault` expects it.
- **The machine kinds of a project**, `V1/AccessHttp.cs:650-696`, are set without a look at the key/value policy or at the actor.
- **The access audit** records `RequireMtlsForSecretDelivery` in the view of the policy (`Backend.Core/src/Accessing/Audit/AccessAuditValues.cs:83`).
- **Clients**: `SecretsPolicyCard.vue` of the admin UI (a switch, sent with every save), `sform story kv policy set --require-mtls`, the MCP tool `set_key_value_policy`, and the texts for the withheld reason in `sform`, the MCP server, the .NET provider and both SDKs.

## Decisions taken in the issue

1. One setting, "Only these machines get secrets", with two boxes: **certificate** (kinds `Certificate` and `CertificateAndApiKey`) and **federated**. Nothing is ticked by default.
2. The same table for reading and writing:

   | Ticked | API key | Client credentials | Federated | Certificate |
   | --- | --- | --- | --- | --- |
   | nothing | yes | yes | yes | yes |
   | certificate | no | no | no | yes |
   | federated | no | no | yes | no |
   | both | no | no | yes | yes |

3. For a secret, the API checks only this setting.
4. A box can be ticked only when one of its kinds is enabled in the project and offered by the deployment. Unticking always works.
5. A project without a stored policy gets the new default. A stored policy keeps its meaning.
6. Whatever gives secrets to more machines is refused to an AI assistant.

## Proposed Changes

### 1. No fallback to a kind nobody asked for

`MachineAuthenticationPolicies.Resolve` falls back to `DefaultCredentialKind` only when the project requested no kind at all (no stored policy, or one without kinds). When every requested kind is turned off or unknown, the effective policy enables none: `EnabledCredentialKinds` is empty and `CredentialKind` is null.

- `IsEnabled` answers `false` for every kind of such a policy, so the API key middleware, the bearer check, the token exchange and the shared certificates refuse without a change.
- `PolicyAwareMachineAccessService.CreateMachineAccessAsync` reads `policy.CredentialKind!.Value`. Without a kind it throws `MachineAccessNotSupportedException`: "The project … enables no machine credential kind that this deployment offers."
- `MachineCredentialPolicy` joins the enabled kinds in its message; an empty list reads "none".

### 2. The contract

```csharp
// Which machines a project can limit its secrets to.
public enum SecretDeliveryKind { Certificate = 0, Federated }

public enum SecretDeliveryAvailability { Available = 0, NotEnabledInProject, NotOffered }

public record class SecretDeliveryOption
{
    public required SecretDeliveryKind Kind { get; init; }
    public required SecretDeliveryAvailability Availability { get; init; }
}
```

`KeyValuePolicy` gets two members and keeps the old one:

| Member | Meaning |
| --- | --- |
| `SecretDeliveryKinds` | The ticked boxes, distinct and in enum order. Empty: every machine with the scope. |
| `SecretDeliveryOptions` | Read-only and never stored: per box, whether it can be ticked now, and why not. Every Reader gets it, because the machine authentication policy needs a Contributor. |
| `RequireMtlsForSecretDelivery` | Computed: `true` while `SecretDeliveryKinds` is not empty. For older clients and an older API. |

- **Stored documents.** A document without `SecretDeliveryKinds` is read by its old member: `true` is `[Certificate]`, `false` is empty. No migration.
- **An older API** (a rollback) reads `true` whenever a box is ticked, so it withholds more, never less. A policy it saves loses the new member and is `[Certificate]` or empty afterwards.
- **The name of the reasons.** 424-481 adds "not in the plan" as a further `SecretDeliveryAvailability` later.

`KeyValuePolicyUpdate` gets `SecretDeliveryKinds` (nullable). What a body does:

| `SecretDeliveryKinds` | `RequireMtlsForSecretDelivery` | Result |
| --- | --- | --- |
| missing | missing | unchanged |
| given | missing, or the same (`true` for a set that is not empty) | the given set |
| given | the opposite | `400 InvalidSecretDelivery` |
| missing | `true` | unchanged when a box is ticked, else `[Certificate]` |
| missing | `false` | empty |

An unknown kind is `400 InvalidSecretDelivery` too. New clients send both members, so an API that doesn't know the new one still closes the secrets, and compare the answer with what they sent.

### 3. The rules in one place

`Backend.Core/src/KeyValues/Policy/SecretDelivery.cs`, a static class:

- `Accepts(kinds, MachineCredentialKind)`: the table above by kind, for the hints and for "who loses".
- `Accepts(kinds, bool hasCertificate, bool isFederated)`: the table by what the request proved. Used by the enforcement.
- `Widens(before, after)`: whether a kind of machine is accepted that wasn't. Ticking `Federated` next to `Certificate` widens, and so does a move from one box to the other. 424-282 can use it for the step-up.
- `Requested(current, update)`: the table of the update.
- `Options(MachineAuthenticationPolicy effective, MachineAuthenticationOptions options)`: per box `NotOffered` when the deployment turns off all its kinds, `NotEnabledInProject` when the project enables none of the offered ones, else `Available`.

### 4. Enforcement and the reason

`GetSecretRightsAsync` withholds both rights of a machine when `Accepts(policy.SecretDeliveryKinds, hasCertificate, isFederated)` is false. `hasCertificate` is the validated certificate of the request, and `isFederated` the validated token of a federated machine; the stored kind is not used.

`SecretRights` names the withheld rights after the setting (`IsReadWithheldByDelivery`, `IsWriteWithheldByDelivery`) and keeps the set, which decides the reason:

| Ticked | Header | Error code | Message |
| --- | --- | --- | --- |
| certificate | `mtls-required` | `403 MtlsRequired` | only machines with a certificate |
| both | `mtls-required` | `403 MtlsRequired` | only machines with a certificate, and federated machines |
| federated | `federation-required` | `403 FederationRequired` | only federated machines |

The two reasons get different letters in the ETag (`w`, and `f` for the new one), so a `304` never carries the header of the other.

### 5. Saving the setting

`CosmosKeyValuePolicyService.UpdateAsync`:

- **A sent value is stored** when it differs, or when nothing is stored yet (`Version` 0). The audit of the key/values says `machines=any`, `machines=Certificate`, `machines=Federated` or `machines=Certificate+Federated` in place of `mtls=…`.
- **A box that becomes ticked** must be `Available`, else `409 SecretDeliveryKindNotAvailable` with the reason in the message. A box that is ticked already is never checked, so an unrelated save (the admin UI sends the setting with every save) works after a kind is gone.
- `GetAsync`, `UpdateAsync`, `VerifyByokAsync` and `RotateAsync` answer with `SecretDeliveryOptions` filled; it is removed before a save.
- The view of the access audit gets `SecretDeliveryKinds` and keeps `RequireMtlsForSecretDelivery`, so old and new records compare.

### 6. An AI assistant can't widen

Both checks are for a request through an actor under `NoSecretReveal`, in every build, after the role check. They answer `403 ActorRestricted` with a message that names what was refused.

- **`SetKeyValuePolicy`**: refused when `Widens(current, requested)`. The update then carries the version that was compared (`ExpectedVersion`), so a change in between answers `409` and not a wider policy.
- **`PutMachineAuthentication`**: refused when the effective policy gains a kind that the setting accepts and the project has a machine of that kind with a secrets scope. Without such a machine nothing is given out, because the assistant can't create one either.

Closing (ticking the first box, dropping a kind) stays possible.

### 7. OpenAPI and the SDKs

- Descriptions of the two policy routes, of `403` (the new code) and of the header. A new snapshot `open.api.v0.10.<n>.json`; the C# SDK by NSwag and the TypeScript SDK by Orval.
- `SecretsWithheldReasons.FederationRequired` in the C# SDK, `federation-required` in `SecretsWithheldReason` of the TypeScript SDK.
- The C# SDK gets a small hand-written `SecretDelivery` for `sform` and the MCP server: the set of a policy (also of an older API), which kinds it accepts, and the names of the machines as people read them.
- The conformance suite gets a vector for `403 FederationRequired` and one for the new header value; its version goes up.

### 8. The .NET provider, sform and the MCP server

- **Provider**: the message for `federation-required`, and `mtls-required` no longer says that a certificate is the only way.
- **`sform story kv policy set`** gets `--secrets-for certificate|federated|any` (repeatable, or separated by commas). `--require-mtls` stays for scripts; both together are refused. When the answer isn't what was asked for, because the API is older, the command says so and fails.
- **`sform account machine create`** warns when the new machine has a secrets scope and the setting excludes its kind. **`machine-auth`** warns when a ticked box has no enabled kind left: secrets stay closed, and how to open them. Both read the policy after the change; if that fails, the command still succeeds.
- **MCP**: `set_key_value_policy` takes `secretDeliveryKinds` in place of `requireMtlsForSecretDelivery`; the descriptions say that an assistant can't widen. `create_machine` and `set_machine_authentication_policy` add the same warnings to their results.

### 9. The admin UI

- **Settings, Secrets**: the switch becomes the group "Only these machines get secrets" with the boxes "Machines with a certificate" and "Federated machines". The text below says who gets secrets now.
  - A box that isn't available is disabled while it is unticked, with the reason: the deployment doesn't offer it, or no kind for it is enabled in "Machine authentication". It never recommends what the deployment doesn't offer.
  - A ticked box without a kind shows a warning, and can be unticked.
  - Saving asks first when the change widens (it names the kinds that gain) and when machines lose their secrets (it names them).
- **Settings, Machine authentication**: saving without the last kind of a ticked box opens a dialog with three answers.

   | Boxes left | Text | Answers |
   | --- | --- | --- |
   | none | names every enabled kind that would gain access, also to write with `Secrets.Write` | *Open secrets to every machine*, *Keep them closed*, *Cancel* |
   | the other one | nothing opens to other machines | *Untick the box*, *Keep it ticked*, *Cancel* |

  The first answer saves the machine kinds and then the setting, with the policy read again in between. If the second save fails, the secrets stay closed and the page says so.
- **New machine** and the **machine detail** show a hint when the machine has a secrets scope and the setting excludes its kind.
- The mock API follows the same rules.

### 10. Tests

- `Backend.Core/test`: the fallback, the whole table of `Accepts`, `Widens`, `Requested`, `Options`, and the stored shapes (old document, new document, both orders of the members).
- `Api.Functions/test`: the table for reads and writes with a certificate, an API key, client credentials and a federated token; the reasons, headers, codes and ETags; the two checks of an actor; no change for people.
- `Backend.CosmosDb/test`: a value equal to the default is stored, a box is checked only when it becomes ticked, unticking without a kind, the audit, an old document.
- `Access.Certificates/test`: a creation in a project without an enabled kind.
- `Cli/test`, `Mcp/test`, the provider, both SDKs and the conformance runners.
- The admin UI: unit tests of the card, the dialog and the hints, and the mock.
- The automation suites: the tests, page objects and catalogues that use the old switch and the option.

### 11. Documentation and scripts

- `key-values.md`, `authentication.md`, `access.md`, `mcp.md`, `configuration-provider.md`, `inheritance.md`, `conformance.md`, the readme files of the SDKs and of the GitHub Action, and the public pages (`sform.md`, `github-action.md`, `using-the-platform.md`, `cheat-sheet.md`).
- The runbook of production and the load-test scripts, which set `--require-mtls true` at their end: production refuses that now, because it offers no certificates.

## Order of work

1. This plan.
2. The fallback (section 1).
3. The API with its contract and tests (sections 2 to 6).
4. OpenAPI, both SDKs and the conformance suite (section 7).
5. The provider, `sform` and the MCP server (section 8).
6. The admin UI (section 9) and the automation suites.
7. Documentation and scripts (section 11).
8. The review.

**Deploy the API before the admin UI.** With an older API, the admin UI shows the setting as the old rule and reports a box it could not save.

## Not included

- Plans and the promotion of a higher plan (424-481), and certificates in production (424-461).
- The step-up for changes that widen (424-282): `Widens` is ready for it.
- The sentence "no long-lived keys" in the draft of the data processing agreement. It needs its own issue.
