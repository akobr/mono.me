# User Authentication

Storyteller accepts user bearer tokens from one identity provider per deployment: **Microsoft Entra ID**, **WorkOS AuthKit** or **Keycloak**. The provider only proves who the caller is, and a user token needs one scope, `User.Impersonation`. What a user may do in organizations and projects is decided by Storyteller's own account roles in Cosmos. An actor such as the [MCP server](mcp.md) acts for a user with a Storyteller user token, which it gets from the [user token exchange](#user-token-exchange).

Machine credentials (structured `2s.` API keys, mTLS certificates and [workload identity federation](#machine-access-with-workload-identity-federation)) do not depend on the user provider. They work the same under any of them. A federated machine has no secret: it exchanges a token of its own platform (GitHub Actions, Kubernetes, Vercel, Azure managed identity, AWS, Google Cloud) for a short-lived Storyteller token. Which kinds a project's machines may use is set by its [machine authentication policy](#machine-authentication-policy).

## Selecting the provider

`Auth:Provider` picks the provider when the Functions host starts.

| Value | Behaviour |
|---|---|
| missing or empty | Entra ID, the default. |
| `EntraId` | Entra ID. |
| `AuthKit` | WorkOS AuthKit. |
| `Keycloak` | Keycloak, one realm. |
| anything else | The host fails to start. |

The value is case-insensitive. Settings are validated at startup, so a missing required value stops the host instead of failing on the first request.

### Entra ID settings

| Key | Required | Notes |
|---|---|---|
| `Auth:TenantId` | yes | Tenant used for the OpenID metadata; API routes do not pin it (see below). A GUID, or a verified domain, pins the subject tokens of the [user token exchange](#subject-tokens) to that tenant; `common` and `organizations` accept the token's own tenant. |
| `Auth:ClientId` | yes | API application ID. Tokens must have the audience `api://{ClientId}` or `{ClientId}`. |
| `Auth:AppRoles:<MachineScope>` | no | The app role ID of each machine scope, for example `Auth:AppRoles:AnnotationRead`, used by Entra ID machine access. See [Entra ID app registrations](#entra-id-app-registrations). |

A token whose `azp` (v1: `appid`) is not `Auth:ClientId` is a machine with that id; the tokens of the API's own application are users. A user token must carry `tid` and `oid` as GUIDs, because they make its [account id](#account-ids); a user token without them gets `401`. The validator accepts the issuers of every tenant (`https://login.microsoftonline.com/…` and `https://sts.windows.net/…`) and does not pin `Auth:TenantId`, which is why the account id carries the tenant.

### AuthKit settings

| Key | Required | Default | Notes |
|---|---|---|---|
| `Auth:AuthKit:ClientId` | yes | | WorkOS client ID (`client_…`). |
| `Auth:AuthKit:Issuer` | yes | `https://api.workos.com/` | Must match the token's `iss`. Use your custom auth domain if one is configured. |
| `Auth:AuthKit:JwksUri` | no | `{ApiBaseUrl}/sso/jwks/{ClientId}` | Must be HTTPS. |
| `Auth:AuthKit:ApiBaseUrl` | no | `https://api.workos.com` | Used to build the default JWKS URL. Must be HTTPS. |
| `Auth:AuthKit:Audiences:*` | no, but set it before the WorkOS environment gets a second application | none | The audiences of the deployment's WorkOS applications: a user token must carry one of them (see [Several WorkOS applications](#several-workos-applications)). When it lists any, `Audience` is ignored. Entries are trimmed; a blank entry stops the start. |
| `Auth:AuthKit:Audience` | no, but set it (or `Audiences`) in production | | The single audience, from before `Audiences`. When set and `Audiences` is empty, tokens must carry this `aud` (trimmed). When both are empty, the audience is not checked. |
| `Auth:AuthKit:DefaultUserScopes:*` | no | none | Scopes given to every signed-in user. Only `User.Impersonation` counts, see [Scopes for users](#scopes-for-users). |
| `Auth:AuthKit:PermissionMap:<slug>` | no | none | Maps a WorkOS permission slug to exactly one Storyteller scope: `User.Impersonation` for users, or a [machine scope](#scopes-of-machines). |
| `Auth:AuthKit:ApiKey` | no | | WorkOS management key (`sk_…`). Used to look up a user's email and name at account registration when the token lacks them, and to send invitation emails. Keep it in Key Vault, never in plain settings. |
| `Auth:AuthKit:RequireVerifiedEmail` | no | `true` | Accepting an invitation needs a verified email. When the token has no `email_verified` claim, the email counts as verified only if this is `false`. |
| `Auth:AuthKit:AuthKitDomain` | no | | `https://<subdomain>.authkit.app` or your custom domain. Enables the AuthKit OAuth flows in the OpenAPI document and is returned by the discovery endpoint. Together with `MachineOrganizationId` it turns on M2M machine access. |
| `Auth:AuthKit:MachineOrganizationId` | no | | WorkOS organization (`org_…`) that owns the M2M applications Storyteller creates. Setting it (with `AuthKitDomain`) turns on M2M machine access, which then also requires `ApiKey`. |

Example `local.settings.json` values:

```json
"Auth:Provider": "AuthKit",
"Auth:AuthKit:ClientId": "client_01H...",
"Auth:AuthKit:Audience": "https://storyteller.42for.net",
"Auth:AuthKit:DefaultUserScopes:0": "User.Impersonation"
```

With several WorkOS applications, list their audiences in place of the single value: `"Auth:AuthKit:Audiences:0": "<audience of the first application>"`, `"Auth:AuthKit:Audiences:1": "…"`. As app settings: `Auth__AuthKit__Audiences__0`, `Auth__AuthKit__Audiences__1`.

### Keycloak settings

The users of one Keycloak realm sign in under `Auth:Keycloak`. This section is not the root `Keycloak` section of [Keycloak confidential clients](#keycloak-confidential-clients), which names the server, the realm and the admin credentials Storyteller creates machine clients with. Both may name the same realm.

| Key | Required | Default | Notes |
| --- | --- | --- | --- |
| `Auth:Keycloak:Issuer` | yes | | The realm issuer, `{server}/realms/{realm}`. Must match the token's `iss`; only a trailing `/` may differ. The keys come from the realm's OpenID metadata. HTTPS, except for a loopback host (a local Keycloak). |
| `Auth:Keycloak:Audience` | yes | | The `aud` a user token must carry. Keycloak's default `aud` is `account`, so add an audience mapper with this value to the clients people sign in with. |
| `Auth:Keycloak:AllowedClientIds:*` | yes | none | The clients (`azp`) whose user tokens are accepted: at least one, and no blank entry. The audience alone is a weak gate in Keycloak: the audience-resolve mapper of the default `roles` scope adds a client to the `aud` of every client's token once the user holds a role of that client. |
| `Auth:Keycloak:ClientId` | no | | The public client that sign-in clients use, returned by the [discovery endpoint](#discovery-endpoint). When set, it must be one of `AllowedClientIds`. |
| `Auth:Keycloak:DefaultUserScopes:*` | no | none | Scopes given to every signed-in user. Only `User.Impersonation` counts, see [Scopes for users](#scopes-for-users). |
| `Auth:Keycloak:RoleMap:<role>` | no | none | Maps a role of the token to the scopes it adds, `User.Impersonation` in practice. A realm role is keyed by its name, a client role as `{client}:{role}`, so a role of the same name in another client grants nothing. |

Every failure is reported at startup at once. Example `local.settings.json` values:

```json
"Auth:Provider": "Keycloak",
"Auth:Keycloak:Issuer": "https://keycloak.example.com/realms/storyteller",
"Auth:Keycloak:Audience": "storyteller-api",
"Auth:Keycloak:AllowedClientIds:0": "storyteller-ui",
"Auth:Keycloak:DefaultUserScopes:0": "User.Impersonation"
```

`RoleMap` keys of client roles contain `:`. In JSON, write the key as an object key under `RoleMap`. In flat keys and environment variables, append it to the path, for example `Auth__Keycloak__RoleMap__storyteller-api__user` for the role `user` of the client `storyteller-api`.

## How AuthKit tokens are checked

`BearerAuthenticationMiddleware` runs after the machine-credential middleware and hands `Authorization: Bearer` tokens to `AuthKitBearerTokenValidator`:

* The signature must be **RS256**, using a key from the AuthKit JWKS. The key set is cached and refreshed. A token signed with an unknown key ID returns 401 and triggers a refresh of the key set, so a rotated key is picked up.
* `iss` must equal `Auth:AuthKit:Issuer`. The comparison is case-sensitive, and only a trailing `/` may differ.
* `aud` must hold one of `Auth:AuthKit:Audiences`, or, while that list is empty, `Auth:AuthKit:Audience`. One matching value is enough when the token carries an array. The comparison is case-sensitive, and only a trailing `/` may differ. A token without `aud` is refused. When neither setting is set, `aud` is not checked.
* `exp` and `nbf` are enforced with a 30-second clock skew.
* `sub` must be a WorkOS user ID (`user_…`). Other subjects are rejected.
* A user token must not carry a top-level `act`, whatever its value (an object, a string, `null`, even `[]`). WorkOS puts `act` into the tokens of an [impersonated session](https://workos.com/docs/authkit/impersonation): a dashboard member signed in as the person, and `act.sub` is the member's email. 2S does not support impersonation, because accepting the token would serve and record the person, not the impersonator. The validator reads the validated payload, not only its claims, because IdentityModel turns `"act": []` into no claim at all. Such a token gets **401** on every route, and the validator logs one Warning: `An AuthKit user token of {Subject} is refused: it names an actor (act.sub {Actor}), a WorkOS impersonation`, with the validated `sub` and `act.sub`. `act.sub` is cut to 256 characters, and control characters become `?`. A `null`, an array or an `act` without a string `sub` is logged as `(no act.sub)`. The log never holds the token or the `act` JSON. A token that fails the checks above (a wrong signature, expired) is not logged as an impersonation. The [user token exchange](#subject-tokens) refuses such a subject token too.

An invalid token gets **401**. If the JWKS cannot be fetched, the response is **503** with `Retry-After: 5`, so clients keep their token and retry. A request that a machine credential (an API key, a certificate) already authenticated runs as that machine, and its bearer token is not read at all.

Supporting impersonation would be a decision of its own. It would need `act.sub` as the `Via` of the [audit stamps](audit-stamps.md#the-actor), no secret read or write for the session (as the [restrictions of actors](#restrictions-of-actors) withhold them), and a log of every request. Until then, keep impersonation off in the WorkOS dashboard (see [AuthKit dashboard setup](#authkit-dashboard-setup)).

Debug builds of the Functions app (`DEV_AUTH`) decode bearer tokens without checking them. They still run the configured provider's claim normalization. [Storyteller tokens](#storyteller-tokens), of federated machines and of the [user token exchange](#user-token-exchange), are the exception: their signature, issuer, audience and lifetime are always checked, and so are the actor, the client app and the restrictions of a user token. A provider token issued to an actor of the exchange is refused in every build too (see [Storyteller user tokens](#storyteller-user-tokens)). For users, Debug builds also skip the `User.Impersonation` check and the project role check, so they also serve requests without an identity, which become `System`. The view transfer routes are the exception: they answer `401` to a request without credentials in every build. The checks of machines (the machine document, the credential policy, the annotation restriction and the [scopes](#scopes-of-machines), stored and carried), including the per-call checks of federated machines, run in every build, and so do the refusal of machines on the routes for users only and the [restrictions of actors](#restrictions-of-actors). The [step-up](#recent-sign-in-step-up) is off in Debug builds unless `Auth:StepUp:Enabled` is set; set, it decides in every build. A Debug build therefore refuses to start unless the host environment is `Development` (which `func start` sets, also under Aspire) and none of the hosting variables is set: `WEBSITE_SITE_NAME`, `WEBSITE_INSTANCE_ID`, `WEBSITE_POD_NAME`, `LEGION_SERVICE_HOST` (App Service and every Azure Functions plan, Flex Consumption included), `CONTAINER_APP_NAME` (Container Apps) and `KUBERNETES_SERVICE_HOST` (Kubernetes, AKS). So it never serves the Function App, App Service, Container Apps or Kubernetes, whatever its `AZURE_FUNCTIONS_ENVIRONMENT`; on any other host (a VM, plain Docker, Container Instances) only the environment name refuses it, so such a host never sets `Development`. The worker stops with an exception whose message starts with `DEV_AUTH`, which the Functions host logs. A deployed API is a Release build (`dotnet publish -c Release`).

## How Keycloak tokens are checked

When `Auth:Provider` is `Keycloak`, `BearerAuthenticationMiddleware` hands `Authorization: Bearer` tokens to `KeycloakBearerTokenValidator` first:

- Only a token whose `iss` is `Auth:Keycloak:Issuer` is checked; only a trailing `/` may differ. Tokens of other issuers fetch no keys, so an unreachable realm does not answer `503` to them.
- The signature must be **RS256**, using a key from the realm's OpenID metadata. A token signed with an unknown key ID returns 401 and triggers a refresh of the metadata, so a rotated key is picked up by the next token.
- `aud` must contain `Auth:Keycloak:Audience`.
- `exp` is required, and `exp` and `nbf` are enforced with a 30-second clock skew.
- The token must be a person's access token: it has a `sub`, it is not a service account's (no `client_id` or `clientId` claim, and no `preferred_username` that starts with `service-account-`), and its `typ` is `Bearer`, which Keycloak puts on every access token: an ID token has `ID`, and a token without `typ` is refused.
- `azp` must be one of `Auth:Keycloak:AllowedClientIds`.

An invalid token gets **401**. If the metadata cannot be fetched, the response is **503** with `Retry-After: 5`. A token the user validator refuses goes to the machine validator of the issuer only when [Keycloak machine access](#keycloak-confidential-clients) is registered, and that validator accepts service-account tokens only, so a person's token is never a machine, whatever its `azp`.

## Claims seen by the API

### Account ids

Each provider names a person's account by its own stable id, the `Account.Id` of Storyteller. One function, `UserIdentity.GetAccountId`, decides it for every user call and for the [user token exchange](#user-token-exchange), and the API reads it as `sub`:

| Provider | Account id | Why |
| --- | --- | --- |
| `EntraId` | `{tid}:{oid}`, two GUIDs in lower case | `oid` is the same for a person in every application of the tenant, while Entra's `sub` is pairwise per application. The tenant keeps tenants apart, because the API's Entra validator does not pin the tenant. |
| `AuthKit` | `sub`, the WorkOS user ID (`user_…`) | The same in every client and issuer of the WorkOS environment. |
| `Keycloak` | `sub` | The user ID of the realm, the same for every client. |

- **Entra ID.** The validator replaces `sub` with `{tid}:{oid}` and keeps the token's pairwise `sub` as `entra_sub`; `tid` and `oid` are read under their raw or mapped claim names. A user token without a GUID `tid` and `oid` gets `401`. Under `DEV_AUTH` such a token keeps no `sub`, so it has no identity. `tid` is the tenant the person signed in to: a B2B guest who signs in through another tenant has a guest object there, and so another account id than through its home tenant.
- **The start log.** Under Entra ID the host logs once at start: "Entra ID accounts are keyed by {tid}:{oid} of the user token. Accounts registered under another identity provider, or under the pairwise Entra sub, do not resolve."
- **The registration guard.** Under Entra ID, account registration (`POST v1/access/account`) and the acceptance of an invitation, which creates the invitee's account when there is none, take the id only in the form `{guid}:{guid}`. Declining an invitation checks it too. Any other id answers `500` and creates no account.
- **DbCreator.** DbCreator seeds the owner of the organization it creates under `baseAccount:id` (environment variable `baseAccount__id`; the Aspire host passes its `BaseAccount:Id` user secret on). Under Entra ID, set it to the owner's `{tid}:{oid}`; without it, DbCreator seeds its legacy owner id, a pairwise `sub` that no longer resolves. An id with `:` that is not two lower-case GUIDs stops DbCreator before it writes anything. Under AuthKit or Keycloak, it is the owner's `sub`.

### AuthKit claims

AuthKit claims are mapped to the Entra-style claims the endpoints already read.

| Claim | Source in the AuthKit token |
|---|---|
| `sub` | `sub` (`user_…`). This is the Storyteller account ID. |
| `name` | `name`, else `first_name` + `last_name`, else `given_name` + `family_name`, else `email`. Blank values are skipped. |
| `preferred_username` | `preferred_username`, else `email`. |
| `scp` | `DefaultUserScopes` plus each `permissions` entry mapped through `PermissionMap`, as one space-separated value. For a user only `User.Impersonation` counts. |
| `auth_time`, `org_id`, `sid`, `permissions`, `role`, … | Passed through unchanged. `auth_time` is the time of the person's last active sign-in, which the [step-up](#recent-sign-in-step-up) judges. |
| `act` | None: a user token with `act` is refused ([How AuthKit tokens are checked](#how-authkit-tokens-are-checked)). |

Any `scp`, `roles` or `azp` claim in the token itself is dropped, so a JWT template cannot grant scopes directly. Permissions without a `PermissionMap` entry grant nothing, and slug lookup is case-sensitive.

Account registration (`POST v1/access/account`) needs `preferred_username` and `name`. Token claims are used first. When either is missing and `Auth:AuthKit:ApiKey` is set, Storyteller reads the user from `GET /user_management/users/{sub}` and fills only the missing values: `email` becomes the user name, and `first_name last_name` (else `email`) becomes the name. The lookup happens only at registration, and a WorkOS error fails the request with 500. Without the key, the token must carry at least `email`; see the JWT template below. Entra ID has no lookup and still needs both claims in the token.

### Keycloak claims

Keycloak claims are mapped the same way, from the token alone:

| Claim | Source in the Keycloak token |
| --- | --- |
| `sub` | `sub`. This is the Storyteller account ID. |
| `name` | `name`, else `given_name` + `family_name`, else `preferred_username`, else `email`. Blank values are skipped. |
| `preferred_username` | `preferred_username`, else `email`. |
| `scp` | `DefaultUserScopes` plus the `RoleMap` entries of the token's realm roles (`realm_access.roles`, by name) and client roles (`resource_access.{client}.roles`, as `{client}:{role}`), as one space-separated value. For a user only `User.Impersonation` counts. |
| `azp`, `auth_time`, `email`, `email_verified`, … | Passed through unchanged. Keycloak puts `auth_time` into access tokens through the `basic` client scope. |

Any `scp`, `roles` or `…/scope` claim in the token itself is dropped, so a token mapper cannot grant scopes directly. Roles without a `RoleMap` entry (`default-roles-{realm}`, `offline_access`, `account:manage-account`, …) grant nothing, and role lookup is case-sensitive. Keycloak has no profile lookup, so registration needs `preferred_username` or `email` in the token (see [Registering a Keycloak user](#registering-a-keycloak-user)).

Invitations under Keycloak are matched against the `email` claim only, never `preferred_username`, which a realm may let its users choose. The email counts as verified only when `email_verified` is `true`; a token without the claim counts as unverified, so its own invitations are not listed and cannot be accepted (see [Members and invitations](access.md)).

### Changed user names

Whoever can change a person's email at the identity provider can then sign in as that person, for example a WorkOS dashboard member who also deletes the person's MFA factors. The `sub`, and so the account and its roles, stays the same. The user name that registration stored on the account (`Account.UserName`) is the evidence. It is never refreshed, so the API compares it with the token's user name and logs a change. It only logs: the call is served, and the stored name stays.

* **What is compared.** The token's user name is read as registration reads it: the first of `preferred_username`, `unique_name` and `upn`, trimmed. Under AuthKit that is the token's `preferred_username`, else its `email` (the production JWT template sets only `email`). A `preferred_username` in the token would hide a changed `email`. Without either claim the token names nobody and nothing is compared (registration then asks WorkOS for the email instead). The names are compared ignoring case.
* **Where.** `GET v1/access/account` compares them. The admin UI calls it at the start of each session, and `sform` in its account commands. So does the [user token exchange](#the-user-token-endpoint) where it reads the account, at each MCP sign-in. Both read the account anyway. Other routes do not compare.
* **Not compared.** A delegated request is never compared, because it carries the stored names. Neither is a token decoded under `DEV_AUTH`, because it is not checked. A token without a user name gives no evidence, and neither does a blank stored name or a stored name that equals the account id (an owner DbCreator seeded before the person signed in).
* **The log.** One Warning per call that sees a change, with `AccountId`, `Channel` (`account` or `token-exchange`), `StoredUserName` and `TokenUserName`:
  * `The user name of the account {AccountId} differs from the stored one at {Channel}: {StoredUserName} -> {TokenUserName}`;
  * for an account that is an `Administrator` or `Owner` of any organization or project (its own access map), `The user name of the elevated account {AccountId} differs from the stored one at {Channel}: {StoredUserName} -> {TokenUserName} (Administrator or Owner of {ElevatedAccessPoints})`, with at most 20 points named.

  Both are Warnings, so Sentry gets them only as breadcrumbs, while Application Insights keeps both user names for its retention (30 days). An alert belongs on the elevated message:

  ```kusto
  traces
  | where severityLevel == 2
  | where message startswith "The user name of the elevated account"
  ```

* **Known false positives.** A rename at the provider is logged too, until the stored name matches again: an Entra ID UPN change, a Keycloak user name the realm lets its users choose, a new email of a WorkOS user. So is the base account that DbCreator seeds with its built-in user name, when the owner signs in under another email. Nothing updates `UserName` today, so such a log repeats at each check.

### The time of the sign-in

`auth_time` is when the person last signed in actively, in Unix seconds. A refresh of the token does not move it. Every user validator keeps it under its own name, and the [step-up](#recent-sign-in-step-up) reads it from the claims of the request:

| Token | `auth_time` |
| --- | --- |
| AuthKit | In every access token. Only an active authentication moves it. |
| Keycloak | In access tokens through the `basic` client scope, which also gives `sub`. |
| Entra ID | Not in access tokens by default: it is a claim of ID tokens. A token that carries it keeps the name, because the inbound claim mapping of the validator has no entry for it. |
| [Storyteller user token](#storyteller-user-tokens) | Copied from the subject token at the exchange, when it has one. The validator of the API turns it into the claim `auth_time`. |

A value that is not a non-negative integer counts as none.

## Scopes for users

A user needs one scope, `User.Impersonation`: it says that the token acts for a user. The user's role on the organization or project decides everything else, under any provider. Data scopes in a user token grant nothing, and secret rights come only from the role `ContributorWithSecrets` or higher. A token without `User.Impersonation` gets `401` with no body (Debug builds skip this check). The API only logs the reason, "The token does not act for a user: the scope User.Impersonation is missing.". The [scopes of machines](#scopes-of-machines) are for machines only.

Entra users get `User.Impersonation` as the delegated scope the CLI requests (see [Discovery endpoint](#discovery-endpoint)). AuthKit and Keycloak have no per-API delegated scopes, so pick one of these modes:

* **Default scope (recommended).** Give every user `User.Impersonation`, and let account roles decide, as with Entra (under Keycloak, `Auth:Keycloak:DefaultUserScopes:0`):

  ```json
  "Auth:AuthKit:DefaultUserScopes:0": "User.Impersonation"
  ```

* **Role-driven.** Leave `DefaultUserScopes` empty and map a role of the people who use Storyteller to `User.Impersonation`.
  * AuthKit: define a WorkOS permission on the organization roles whose members use Storyteller, and map it, for example `"Auth:AuthKit:PermissionMap:storyteller:user": "User.Impersonation"`. Users need an organization membership with a role, or `permissions` is empty and the API answers `401`.
  * Keycloak: map a realm role, or a client role as `{client}:{role}`, for example `"Auth:Keycloak:RoleMap:storyteller-user": "User.Impersonation"`. Users without a mapped role get `401`.

A [Storyteller user token](#storyteller-user-tokens) needs neither: it carries the scopes the exchange granted, which always include `User.Impersonation`.

A `PermissionMap` value is exactly one scope string: `User.Impersonation`, or one of the 11 [machine scopes](#scopes-of-machines). When AuthKit machine access is on, the host checks the map at startup and does not start when a value is anything else (for example several scopes separated by spaces, or an unknown string), or when two slugs map the same machine scope. Several slugs may map `User.Impersonation`. Slugs may contain `:`. In JSON, write the slug as an object key under `PermissionMap`. In flat keys and environment variables, append it to the path (`Auth__AuthKit__PermissionMap__storyteller__annotation-read`). Linux app settings restrict which characters a name may contain, so check that your slugs can be written as setting names on your hosting plan.

## AuthKit dashboard setup

1. Note the **client ID** of the environment and set `Auth:AuthKit:ClientId`.
2. Decode a real access token (for example one issued to the AuthKit sample app) and copy its `iss` into `Auth:AuthKit:Issuer`. Tokens the WorkOS API issues (`user_management/authenticate`, used by authkit-js and the CLI's device flow) carry `https://api.workos.com/user_management/<client id>`; check again on a real token when a custom auth domain is configured.
3. Add a **JWT template** so tokens carry an audience and the profile fields Storyteller stores on the account:

   ```json
   {
     "aud": "https://storyteller.42for.net",
     "email": {{ user.email }},
     "email_verified": {{ user.email_verified }},
     "name": "{{ user.first_name }} {{ user.last_name }}"
   }
   ```

   Set `Auth:AuthKit:Audience` to the same `aud`. The template is one per environment and renders into the tokens of every application of the environment, so this `aud` stops telling the deployment's tokens apart once the environment has a second application (see [Several WorkOS applications](#several-workos-applications)). `email_verified` is needed to accept invitations (see [Members and invitations](access.md)). Without it, invitations can only be accepted when `Auth:AuthKit:RequireVerifiedEmail` is `false`. When a user has no first or last name, the template renders a blank or partial `name`, and Storyteller falls back as described above.
4. If you use the role-driven mode, create the permission that maps to `User.Impersonation` and assign it to organization roles. No other permission matters for users; the permissions of machines are described in [AuthKit M2M applications](#authkit-m2m-applications).
5. Enable **CLI Auth** for the environment so `sform` can use the device sign-in. Without it, `POST /user_management/authorize/device` is rejected and `sform account` reports the WorkOS message.
6. For invitation emails, set `Auth:AuthKit:ApiKey` (the management key) and point the environment's invitation link at the admin UI's accept page, for example `https://admin.42for.net/invitations/accept`. Without the key, invitations are still created, but no email is sent.
7. For the admin UI, register its Redirect URI (`/callback`), its default Sign-out URI (`/login`) and its CORS origin in the same environment, as the [WorkOS dashboard checklist](../../../src/Platform/ui.admin/README.md#workos-dashboard-checklist) of the admin UI lists them. Without the Sign-out URI, a sign-out ends on WorkOS' error page `app-homepage-url-not-found`.
8. Keep **user impersonation** off in every environment: Authentication → Features, the "User impersonation" card. It is off by default, it is set per environment, and only a dashboard Admin can turn it on. The API refuses impersonation tokens anyway ([How AuthKit tokens are checked](#how-authkit-tokens-are-checked)), but other applications of the environment may not.
9. Keep the dashboard team small. Name one or two members, give each the least role, and require MFA for each, or SSO whose identity provider enforces MFA. A member can change a user's email or delete their MFA factors and then sign in as that user. The [user name check](#changed-user-names) logs such a change, and [Who can sign in as a user](../Deployment/decisions.md#who-can-sign-in-as-a-user-the-workos-trust-boundary) describes the trust boundary.
10. Set **multi-factor authentication** to **Required** in the production environment, as the [MFA policy](#mfa-policy) asks. Leave it off in an environment whose automation pools sign in with passwords, such as staging.

## Several WorkOS applications

One WorkOS environment may serve several products, each as its own WorkOS **application** ([Applications](https://workos.com/docs/authkit/applications), "Multiple Applications"), so that people have one login and one account for all of them. Every application of the environment issues its session tokens with the **same issuer** (WorkOS: the `iss` "is the same for all applications in the environment", and it names the default application's client id), and one key pair signs every token of the environment. The JWT template, too, is one per environment. So neither the issuer, nor the signature, nor the template's `aud` tells the deployment's tokens from another product's: once the environment has a second application, a token that product gets for a person would also be a token of that person here.

The audience does tell them apart, as WorkOS recommends ("one audience per API", [Verify WorkOS access tokens in your own API](https://workos.com/blog/verify-workos-access-tokens-in-your-own-api)): with Multiple Applications, "tokens carry an `aud` identifying the application". List the audiences of **this deployment's** applications in `Auth:AuthKit:Audiences` (today the admin UI and `sform` share one application, the client id the [discovery endpoint](#discovery-endpoint) returns). The list replaces `Auth:AuthKit:Audience`, so the template's shared `aud` stops counting.

* **Read the values from real tokens.** WorkOS does not document the value of an application's `aud` (the client id, a URL) or what happens when the template sets `aud` as well. Decode a token of each application, after a fresh sign-in and after a refresh, before setting the list.
* **Never list the template's shared `aud`** once another application exists: any token that carries it would pass, and IdentityModel accepts a token when one of its `aud` values is listed. While the list holds the single `Auth:AuthKit:Audience` (the rollout's transition), the API logs a warning at its start: `Auth:AuthKit:Audiences lists the single Auth:AuthKit:Audience {Audience}: …` (compared as `aud` is: ordinally, a trailing `/` may differ).
* **Set the list before the second application exists.** Enabling Multiple Applications changes the `aud` of every token. While WorkOS switches, list the new audience next to the template's, so the deployment's tokens pass before and after; remove the template's before another application is created. If the template's `aud` wins over the application's, drop `aud` from the template, or, should WorkOS then put no per-application value there, the API needs a check of the token's `client_id` claim, which WorkOS documents as "the `client_id` for the current application context" (not built).
* **Machine tokens are not affected.** AuthKit M2M tokens keep their own rule (issuer `AuthKitDomain`, `aud` the environment client id, `sub` = `client_id`, the machine organization; see [AuthKit M2M applications](#authkit-m2m-applications)).
* **The token exchange** refuses an actor whose `SubjectAudiences` names any of these audiences, or the single `Audience` (see [Configuration of the exchange](#configuration-of-the-exchange)).

The production steps are in the [runbook](../Deployment/runbook-azure-production.md#enabling-multiple-applications-in-workos).

## Discovery endpoint

`GET v1/auth/configuration` is anonymous and tells clients such as `sform` how to sign users in. It returns public values only. The management key, permission map, role map, allowed clients, the actors of the user token exchange and machine settings are never included. Property names follow the API's PascalCase convention.

```json
{ "Provider": "EntraId", "ClientId": "303a7632-…", "TenantId": "common",
  "Scopes": [ "api://303a7632-…/User.Impersonation" ], "TokenExchange": { "Enabled": false, "WriteConsents": false },
  "StepUp": { "Enabled": false, "MaxAge": 600 } }

{ "Provider": "AuthKit", "ClientId": "client_01H…", "AuthKitDomain": "https://example.authkit.app",
  "TokenExchange": { "Enabled": true, "WriteConsents": true }, "StepUp": { "Enabled": true, "MaxAge": 600 } }

{ "Provider": "Keycloak", "ClientId": "storyteller-ui", "Issuer": "https://keycloak.example.com/realms/storyteller",
  "TokenExchange": { "Enabled": true, "WriteConsents": false }, "StepUp": { "Enabled": false, "MaxAge": 600 } }
```

`AuthKitDomain` is left out when it is not configured. Under Keycloak, `ClientId` is `Auth:Keycloak:ClientId`, or an empty string when it is not set, and `Issuer` is the realm, whose OpenID metadata names the sign-in endpoints. `TokenExchange.Enabled` tells whether the [user token exchange](#user-token-exchange) is on; which actors may use it is not published. `TokenExchange.WriteConsents` tells whether a person can let a client app write by a [write consent](access.md#write-consents): the exchange is on, and an actor gives some client apps, the trusted or the others, `ReadOnlyWithoutConsent` without `ReadOnly`. `StepUp` is the [step-up](#recent-sign-in-step-up) of this build and provider: `Enabled`, and `MaxAge`, the seconds a sign-in counts. Clients show the window with it and can tell a stale session before they call; the API still decides each request. Send the request without an `Authorization` header: an invalid bearer token is rejected with 401 before any endpoint runs.

## OpenAPI and Swagger UI

The document declares four security schemes:

| Scheme | In the document | The caller sends |
|---|---|---|
| `manual` | HTTP bearer | `Authorization: Bearer` with a user's token, a client-credentials token of the identity provider, or the Storyteller token a federated machine gets from `ExchangeMachineToken`. |
| `integrated` | OAuth2, see below | The OAuth2 sign-in of a user or of a client-credentials client. |
| `apiKey` | API key in the `Authorization` header | `Authorization: ApiKey 2s.<…>.<secret>`, the `ApiKey` scheme included in the value. |
| `mtls` | API key in the `X-ARR-ClientCert` header | The machine's client certificate in the TLS handshake, which the platform's front end passes on in `X-ARR-ClientCert` (see [Certificates](#machine-sign-in-for-pipelines)). OpenAPI 3.0 has no scheme for mutual TLS. |

Each operation lists the requirements it accepts: any one requirement object is enough, and the schemes inside one object are needed together.

| Operations | Requirements | Meaning |
|---|---|---|
| For users and machines | `{manual}`, `{integrated}`, `{apiKey}`, `{mtls}`, `{mtls, apiKey}` | A bearer token (a user, client credentials or a federated machine), the `ApiKey` kind, the `Certificate` kind, or the `CertificateAndApiKey` kind, which is also the only way a shared certificate is accepted. The 403 of the operation names the scopes a machine needs. |
| For users only | `{manual}`, `{integrated}`; `{manual}` alone for the shared certificates | Machines are refused whatever they send. |
| `RenewMachineCertificate` | `{mtls}`, `{mtls, apiKey}` | The machine's own certificate, with its API key when its kind needs both. |
| `ExchangeMachineToken`, `GetCertificateAuthority`, `GetAuthConfiguration`, `GetBuild` | none | Anonymous. `GetCertificateAuthority` only reads, and answers `404` without an authority: see [The machine certificate authority](#the-machine-certificate-authority). `GetBuild` (`GET v1/health/build`, tag `Health`) tells which build runs: see [The running build](error-reporting.md#the-running-build). |

`{integrated}` is left out wherever the scheme is removed (AuthKit without `AuthKitDomain`, below). Whether a machine's kind is accepted also depends on the project's [machine authentication policy](#machine-authentication-policy), and the project can give its secrets only to some kinds of machines (`403 MtlsRequired` or `403 FederationRequired`, see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)). The scheme descriptions say so; the requirements cannot.

`MachineSecurityRequirementDocumentFilter` (`Api.Functions/src/OpenApi/`) adds the machine requirements to the operations with the `manual` scheme whose function is marked `[MachineAllowed]` (`OperationAccess.Machines`), the marks that decide at runtime too (see [Functions open to machines](#functions-open-to-machines)). An anonymous operation has no scheme and gets none, and the renewal of a certificate gets its own two. `[OpenApiSecurity]` attributes can only add alternatives and cannot say `{mtls, apiKey}`. A test checks the marks against the tables of the OpenAPI tests.

Swagger UI lists the four schemes under **Authorize**, and each operation shows the ones it accepts. An `apiKey` value must include the `ApiKey ` prefix. `mtls` works only against a host that accepts `X-ARR-ClientCert` from clients, such as the local Functions host.

The `integrated` OAuth2 security scheme follows `Auth:Provider`:

* **Entra ID:** the implicit and client-credentials flows against `login.microsoftonline.com`. The implicit flow offers one scope, `api://{ClientId}/User.Impersonation`; the client-credentials flow uses `api://{ClientId}/.default`.
* **AuthKit with `AuthKitDomain`:** an authorization-code flow (`{AuthKitDomain}/oauth2/authorize`, `{AuthKitDomain}/oauth2/token`, scopes `openid profile email`) and a client-credentials flow (`{AuthKitDomain}/oauth2/token`). The flows need an OAuth application registered in WorkOS for Swagger UI.
* **AuthKit without `AuthKitDomain`:** the OAuth2 scheme is removed, and only the manual bearer scheme is documented.
* **Keycloak:** an authorization-code flow at the realm (`{Issuer}/protocol/openid-connect/auth`, and `{Issuer}/protocol/openid-connect/token` as the token and refresh URL, scopes `openid profile email`). There is no client-credentials flow, because machines may come from another provider. Without a usable `Auth:Keycloak:Issuer` the OAuth2 scheme is removed.

Known limits of the AuthKit flows today:

* Tokens from the AuthKit domain's OAuth endpoints are issued by the AuthKit domain and signed with `{AuthKitDomain}/oauth2/jwks`. The API accepts them only if `Issuer` and `JwksUri` point there, which in turn rejects device-flow tokens from `https://api.workos.com/`. The API cannot yet accept both token sources at once as bearer tokens; the [user token exchange](#user-token-exchange) accepts the AuthKit domain's tokens next to them through `Auth:TokenExchange:AdditionalIssuers`.
* The client-credentials flow works only for an M2M application Storyteller created (see [Machine access with client credentials](#machine-access-with-client-credentials)), in a project with the `ClientCredentials` policy.
* OpenAPI 3.0 cannot mark a flow as PKCE, and this Swagger UI does not turn PKCE on. Use a confidential OAuth application and enter its client secret in Swagger UI.

## Signing in with sform

`sform account` (aliases `access`, `login`) signs in with a device code under Entra ID or AuthKit: it prints an address and a code, waits while you confirm in a browser, then stores the session. `sform account --browser` also opens the address. Commands that call the API pick up the stored session and refresh it silently.

### Which provider sform uses

The `authentication` section of `app.config.json` decides, in this order:

1. `provider` set to `EntraId` or `AuthKit`: used as configured, together with `clientId` (and `tenantId` for Entra ID).
2. Otherwise, a cached answer of `GET v1/auth/configuration` for the current `general.baseUrl`, kept in `auth.discovery.json` next to the `sform` assembly (in the user's `.42for.net` folder for a build without .NET, in `SFORM_HOME` when that is set).
3. Otherwise, the discovery endpoint itself, called without a token. The answer is cached.
4. If the server has no discovery endpoint (older deployments), Entra ID with the configured `tenantId` and `clientId`, and the scope `api://{clientId}/User.Impersonation`.

```jsonc
"authentication": {
  "provider": "AuthKit",                         // EntraId | AuthKit; leave out to discover
  "clientId": "client_01H…",                     // Entra application ID or AuthKit client ID
  "tenantId": "common",                          // Entra ID only
  "authKitApiBaseUrl": "https://api.workos.com"  // AuthKit only, optional
}
```

One `sform` build therefore follows whichever provider the server at `general.baseUrl` uses. Changing `general.baseUrl` discovers again. `sform account logout` signs out and also deletes `auth.discovery.json`, so the next sign-in asks the server again after a provider switch. A cached answer also keeps the scopes it lists until then, so sign out once when the server hands out other scopes. A [machine sign-in](#machine-sign-in-for-pipelines) uses neither the section nor the cache.

`sform` has no Keycloak sign-in yet. Against a Keycloak deployment it stops with "Unknown sign-in provider 'Keycloak' in v1/auth/configuration. Use EntraId or AuthKit." A Keycloak user registers as in [Registering a Keycloak user](#registering-a-keycloak-user).

### Registering a Keycloak user

Until `sform` and the admin UI sign in under Keycloak, a person registers once by calling the API with an access token of the realm. The token must pass the [checks of API routes](#how-keycloak-tokens-are-checked):

- **Client.** The token is issued to a client listed in `Auth:Keycloak:AllowedClientIds` (its `azp`).
- **Audience.** Its `aud` contains `Auth:Keycloak:Audience`, which an audience mapper on that client adds. The API refuses a token whose `aud` also names an actor's `SubjectAudiences`, so the token a person signs in to the [MCP server](mcp.md) with cannot register.
- **Scope.** The person gets `User.Impersonation` from `Auth:Keycloak:DefaultUserScopes` or from a `RoleMap` entry of one of their roles (see [Scopes for users](#scopes-for-users)).
- **Claims.** The token carries `preferred_username` or `email`; the `profile` and `email` client scopes add them. The account's user name is `preferred_username`, else `email`. Its name is `name`, else `given_name` + `family_name`, else the user name (see [Keycloak claims](#keycloak-claims)).

A token that fails any of these gets `401` with no body. Then:

```bash
curl -X POST "$API/v1/access/account" -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{}'
```

`{}` creates an account without memberships. With `Organization` and `Project`, the call also creates them and makes the person their owner (see [Accounts](access.md#accounts)). A second call answers `400`. A deployment that asks for the [agreements](access.md#agreements) also needs the acceptance in the body:

- `SignedUpAs`: `Business` or `Consumer`, as the person signs up, and `AgeConfirmed`: `true`, that they are at least 18. Without them the call answers `400 SignUpIncomplete`.
- The current versions from `GET v1/access/agreements`: `CustomerLicenseVersion` and, for a business, `DataProcessingVersion`. Without them the call answers `409 AgreementVersionsOutdated`, whose message names them.

```bash
curl -X POST "$API/v1/access/account" -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{ "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "SignedUpAs": "Business", "AgeConfirmed": true }'
```

### AuthKit sign-in

* `sform` calls `POST /user_management/authorize/device`, shows `verification_uri` and the user code (plus the address with the code filled in, and in a terminal a QR code of that address, captioned with the user code; `SFORM_QR_CODE=never` leaves it out), and polls `POST /user_management/authenticate` at the interval WorkOS asks for. `slow_down` adds a second to the interval. `access_denied`, `expired_token` or the end of the code lifetime stop the sign-in with a message.
* If the user belongs to several WorkOS organizations, `sform` lists them and continues with the chosen one.
* The session (access token, refresh token, user, organization) is stored in `~/.42for.net/authkit.cache`, encrypted with DPAPI on Windows, the Keychain on macOS and libsecret on Linux.
* An access token is reused until 60 seconds before it expires. Then the refresh token is exchanged and the stored one replaced, because WorkOS rotates refresh tokens. A file lock (`authkit.cache.lockfile`) keeps two `sform` processes from using the same refresh token. If WorkOS rejects the refresh token, the session is deleted and `sform account` asks for a new sign-in.
* A refresh keeps the time of the sign-in (`auth_time`), so the operations that need a [recent sign-in](#recent-sign-in-step-up) refuse a session older than the window, however fresh its token. The device flow takes no `max_age`, and `sform account logout` clears only the local session; see [The clients](#the-clients) for the way to sign in again.

Entra ID sign-in still uses MSAL with the cache in `~/.42for.net/msal.cache`. The same directory keeps `telemetry.json`, the random installation id of the anonymous usage data `sform` sends to PostHog. It is not a secret and is not protected; [the telemetry section of the sform page](https://42for.net/cli/sform#telemetry) lists what is sent and how to turn it off.

### Machine sign-in for pipelines

`sform` signs in without a device code when machine credentials are in environment variables, for example in a CI/CD pipeline or a GitHub Action. Setting any credential variable switches `sform` to that machine:

* It never asks anyone to sign in: no device code, no browser.
* It never uses or changes the stored user session.
* It stores no credential, no token and no discovery answer. The `authentication` section of `app.config.json` and `auth.discovery.json` do not apply to a machine.

`sform` reads the variables with the shared credential contract of the C# SDK (`StorytellerCredentialVariables`) and signs in with the SDK's `StorytellerCredential`. So one set of variables drives `sform`, `StorytellerCredential.FromEnvironment()` and the [configuration provider](configuration-provider.md#credentials), with the same names, rules and messages ([SDK readme](../../../src/Platform/Storyteller/Sdk.NSwag/README.md#machine-credentials)).

The GitHub Actions variables `ACTIONS_ID_TOKEN_REQUEST_URL` and `ACTIONS_ID_TOKEN_REQUEST_TOKEN` are not credential variables. A job with `permissions: id-token: write` that sets no `STORYTELLER_*` credential still uses the user sign-in. Neither are `IDENTITY_ENDPOINT` and `IDENTITY_HEADER`, which Azure sets on a host with a managed identity.

Commands keep their own confirmations, for example before overwriting an `-e` export file or deleting without `--yes`; a pipeline should not depend on them.

`sform account machine create` prints the variables for the new machine, by their canonical names. The `.env` snippet of the admin UI uses the same names. The admin UI has no snippet for a `Federated` machine yet; use the variables `machine create` prints. Every call of a job needs the matching [scopes](#scopes-of-machines) of its machine: a read the read scope, a write the write scope. A job that exports or imports a view or key/values, writes schemas or templates, deletes, restores or bulk-creates annotations, or protects or restores key/values also needs the matching management scope.

| Variable | Deprecated name | Meaning |
|---|---|---|
| `STORYTELLER_ENDPOINT` | `STORYTELLER_API_URL` | API base URL including `/api`. Required for a machine, and replaces `general.baseUrl`. A user sign-in ignores it, so a stored user session is never sent to another host. |
| `STORYTELLER_PROJECT` | – | Target `<organization>.<project>`, the same format as `-p`. |
| `STORYTELLER_VIEW` | – | Target view. |
| `STORYTELLER_KEY` | – | A machine only: the full key `@{organization}.{project}.{view}.{annotation key}` of the configuration the [provider](configuration-provider.md) of the job reads. Its project and view are a target after `STORYTELLER_PROJECT`, see the target project below. |
| `STORYTELLER_API_KEY` | – | The structured `2s.` API key, sent as `Authorization: ApiKey`. A leading `ApiKey ` scheme, in any case, is removed; `ApiKey` alone is an error. |
| `STORYTELLER_CLIENT_CERTIFICATE` | `STORYTELLER_CERTIFICATE_FILE` | The machine's PKCS#12 file (`.pfx`) that `machine create` wrote. |
| `STORYTELLER_CLIENT_CERTIFICATE_PASSWORD` | `STORYTELLER_CERTIFICATE_PASSWORD` | Its password. |
| `STORYTELLER_CLIENT_ID` | – | The client ID of a `ClientCredentials` machine, or the machine id of a `Federated` one (the `client_id` of the exchange). |
| `STORYTELLER_CLIENT_SECRET` | – | The client secret of a `ClientCredentials` machine. |
| `STORYTELLER_TOKEN_URL` | – | The token URL `machine create` printed. |
| `STORYTELLER_TOKEN_SCOPE` | – | For client credentials, the token scope `machine create` printed; Entra ID needs it. For a `Federated` machine, optional: Storyteller scopes separated by spaces, a subset of the machine's (the `scope` of the exchange), for example `Annotation.Read Configuration.Read`. |
| `STORYTELLER_TOKEN_FILE` | `STORYTELLER_SUBJECT_TOKEN_FILE`, of a `Federated` machine only | With `STORYTELLER_CLIENT_ID` and no client-credentials variable: a `Federated` machine's file holding the platform token, read again before every exchange. Without `STORYTELLER_CLIENT_ID`: a file holding a bearer token, read again before every request and sent as it is. |
| `STORYTELLER_SUBJECT_TOKEN_TYPE` | – | A `Federated` machine, optional: `jwt` (default), `id_token` or `access_token`, in any case, or the full `urn:ietf:params:oauth:token-type:` URN. With a managed identity the default is `access_token`. |
| `STORYTELLER_MANAGED_IDENTITY_RESOURCE` | – | With `STORYTELLER_CLIENT_ID`: a `Federated` machine that gets its platform token from the managed identity of its Azure host, for this resource. The resource is the identifier URI of the app registration that stands for Storyteller, `api://<appId>` (see [Azure managed identity](#azure-managed-identity)). |
| `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` | – | Optional, with the resource: the client id of a user-assigned identity. The system-assigned identity when unset. |
| `ACTIONS_ID_TOKEN_REQUEST_URL`, `ACTIONS_ID_TOKEN_REQUEST_TOKEN` | – | Set by GitHub Actions in a job with `permissions: id-token: write`. The platform token source of a `Federated` machine without a token file and without a managed identity resource. |
| `IDENTITY_ENDPOINT`, `IDENTITY_HEADER` | – | Set by Azure App Service, Functions and Container Apps on a host with a managed identity. Where a `Federated` machine with a managed identity resource asks for its platform token; without them it asks IMDS. |

**Deprecated names.** The older `sform` names still work: a deprecated name is read when its canonical name is unset. Both names set to different values stop `sform` with exit code `2`, for example "STORYTELLER_ENDPOINT and STORYTELLER_API_URL are both set, to different values; set one of them." The same value in both is accepted. `STORYTELLER_SUBJECT_TOKEN_FILE` is no plain alias: set, it always makes a `Federated` machine, never a bearer token file, so it needs `STORYTELLER_CLIENT_ID`. `sform account` prints a line for each deprecated name that is set, also next to its canonical name and also when the sign-in fails, for example "STORYTELLER_API_URL is deprecated; use STORYTELLER_ENDPOINT." Other commands stay quiet about them.

**URLs.** `STORYTELLER_ENDPOINT`, `STORYTELLER_TOKEN_URL` and `ACTIONS_ID_TOKEN_REQUEST_URL` must be `https`, or `http` to `localhost` or a loopback address literal (`127.0.0.1`, `[::1]`), and carry no user info. The endpoint, which paths are appended to, has no query or fragment either. `IDENTITY_ENDPOINT`, which the platform sets, has a wider rule: also `http` to a link-local or private address literal (see **Platform token from an Azure managed identity** below). Without an endpoint, `sform` stops with "Set STORYTELLER_ENDPOINT to the API base URL, for example https://<host>/api." Messages name a variable as it was set, a deprecated name by its own name, and never print a secret: they print file paths, and URLs without user info, query or fragment.

The credential variables decide the kind. Variables of two kinds at once, for example an API key and a client secret, stop `sform` before any call, with a message that names them ("Storyteller credential variables of different kinds are set: …"). `STORYTELLER_CLIENT_ID` and `STORYTELLER_TOKEN_SCOPE` belong to client credentials or to federation, whichever of the two is set. So `STORYTELLER_CLIENT_SECRET` with `STORYTELLER_SUBJECT_TOKEN_FILE` stops, and so does an API key with `STORYTELLER_CLIENT_ID`. `STORYTELLER_TOKEN_FILE` with `STORYTELLER_CLIENT_ID` and no client-credentials variable is a `Federated` machine, as for the provider. `STORYTELLER_MANAGED_IDENTITY_RESOURCE` belongs to federation alone: with a client secret, an API key or a certificate it stops as two kinds, and with a token file it stops with a message that names both.

| Kind | Variables |
|---|---|
| `ApiKey` | `STORYTELLER_API_KEY` |
| `Certificate` | `STORYTELLER_CLIENT_CERTIFICATE` and, when the file has one, `STORYTELLER_CLIENT_CERTIFICATE_PASSWORD` |
| `CertificateAndApiKey` | all three |
| `ClientCredentials` | `STORYTELLER_CLIENT_ID`, `STORYTELLER_CLIENT_SECRET`, and usually `STORYTELLER_TOKEN_URL` and `STORYTELLER_TOKEN_SCOPE` |
| `Federated` | `STORYTELLER_CLIENT_ID` and `STORYTELLER_TOKEN_FILE`, without a client-credentials variable; or, in a GitHub Actions job with `permissions: id-token: write`, `STORYTELLER_CLIENT_ID` alone when it is a GUID; or, on an Azure host with a managed identity, `STORYTELLER_CLIENT_ID` and `STORYTELLER_MANAGED_IDENTITY_RESOURCE`, and `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` for a user-assigned identity. Optionally `STORYTELLER_SUBJECT_TOKEN_TYPE` and `STORYTELLER_TOKEN_SCOPE`. |
| token file | `STORYTELLER_TOKEN_FILE` without `STORYTELLER_CLIENT_ID` |

**Certificates.**

* The certificate goes in the TLS handshake.
* For `http://localhost`, which has no handshake, the SDK sends it in `X-ARR-ClientCert`. The local Functions host accepts that header (`MachineAuth:IsCertificateHeaderFromClientAllowed` in `local.settings.json`).
* **The API reads a client certificate only from that header, and only when `MachineAuth:IsCertificateHeaderFromClientAllowed` is `true`.**
  * The isolated worker never sees the TLS session. In Azure App Service, the front end forwards the handshake certificate in `X-ARR-ClientCert`.
  * The setting defaults to `false`. Then `MachineAuthenticationMiddleware.TryExtractCertificate` ignores the header completely, including the one App Service injects. So no `Certificate` or `CertificateAndApiKey` machine can sign in, and no machine counts as one with a certificate for [secret delivery](key-values.md#only-these-machines-get-secrets).
  * A deployment that uses certificates must set it to `true`; outside development the API doesn't start otherwise ([the checks at the start](#the-machine-certificate-authority)). App Service must also require or accept client certificates (`clientCertMode`), so that it overwrites any `X-ARR-ClientCert` header a client sends. Otherwise anyone who holds a certificate's public part could present it without its private key.
  * The mTLS spec calls the setting development-only. The code does not separate the platform's header from a client's, so that is not how it works today.
* A shared certificate signs in only together with its machine's API key.
* A certificate and an API key of different machines or projects stop `sform` before any call.
* A certificate file that does not exist, cannot be read, does not load with its password or has no private key stops `sform` with exit code `2`; the message names the file and the variable as it was set.

**Client credentials.**

* `sform` posts `grant_type=client_credentials`, `client_id`, `client_secret` and, when it is set, `scope` to the token URL.
* The token is kept in memory for the process. It is renewed 60 seconds before it expires, or halfway through a token that lives less than two minutes; the expiry is `expires_in` (at most a day), else the JWT `exp`, else five minutes. A renewal that fails before the token expires keeps the token until then.
* After a `401` of the API, `sform` gets a new token and sends the request again, once, as for a `Federated` machine below.
* Without `STORYTELLER_TOKEN_URL`, only an AuthKit client (`client_…`) works. `sform` asks `GET {STORYTELLER_ENDPOINT}/v1/auth/configuration` for the AuthKit domain, in every process, and posts to `{AuthKitDomain}/oauth2/token`, only over `https`. This keeps a Keycloak or Entra ID secret from going to WorkOS. Every other client stops with exit code `2`: "Set STORYTELLER_TOKEN_URL to the token URL that sform account machine create printed; only an AuthKit client id (client_…) discovers it." A server that does not sign in with AuthKit, an AuthKit domain that is not `https` or has a path, or a `4xx` of discovery ends with `44`; a `5xx` or a network failure of discovery with `3`.

**Token file.** The file is read before every request, so a token that another process rotates is picked up. The content is trimmed, and a leading `Bearer ` is removed; a file that holds nothing else stops with exit code `2`. Any bearer token the API accepts works, for example a Storyteller token or a client-credentials token, and it is sent as it is: `sform` never renews it.

**Token requests.** The token request of client credentials, the exchange of a `Federated` machine, AuthKit discovery, the GitHub Actions ID token request and the managed identity token request go through the SDK's own HTTP client, which sends no `Authorization` header (except the runner's request token to the runner) and follows no redirect. The managed identity request carries the header of its endpoint, to that endpoint only, and never goes through a proxy.

* Each attempt times out after 5 seconds. A network failure, a timeout, `408`, `429` and a `5xx` other than `501` and `505` are retried up to 3 times, with exponential backoff, and `Retry-After` is honoured. A circuit breaker stops the requests for 30 seconds after half of at least three calls in a minute failed.
* A token request ends after 100 seconds, retries and `Retry-After` waits included, with exit code `3`: "The machine got no token within 100 seconds, retries and Retry-After waits included: the token endpoint, the sign-in discovery or the GitHub Actions runner did not answer, or kept failing." For a machine with a managed identity the message names "the token endpoint or the managed identity endpoint of the host" instead.
* A `4xx` other than `408` and `429` ends with exit code `44`: "The token request to {url} was rejected with 401." A redirect, which is not followed, ends with `44` too ("… was answered with a redirect (302), which is not followed."), and so does a `2xx` without a bearer token ("The token endpoint {url} returned no bearer token.").
* A `408`, `429` or `5xx` after the retries ends with exit code `3` ("The token request to {url} failed with 503."), and so does a network failure ("The token request to {url} failed: {reason}").
* Messages include the `error` and `error_description` of an OAuth answer. They name URLs without user info, query or fragment, and never contain a secret.

**Federation.** A `Federated` machine exchanges a platform token for a Storyteller token at the [token endpoint](#the-token-endpoint) of the target project.

* The endpoint is `{STORYTELLER_ENDPOINT}/v1/{organization}/{project}/access/token`, with a trailing `/` of the URL removed, and the organization and project escaped, in the case the command names them.
* `sform` posts `grant_type=urn:ietf:params:oauth:grant-type:token-exchange`, `client_id`, `subject_token`, `subject_token_type` and, when it is set, `scope`.
* `STORYTELLER_SUBJECT_TOKEN_TYPE` is sent as its URN. `jwt` fits GitHub Actions, Kubernetes, AWS and Vercel, `access_token` an Azure managed identity, and `id_token` Google Cloud. With `STORYTELLER_MANAGED_IDENTITY_RESOURCE` the default is `access_token`, so the variable is not needed there.
* **Platform token from a file.** `STORYTELLER_TOKEN_FILE` (or the deprecated `STORYTELLER_SUBJECT_TOKEN_FILE`) is read again before every exchange and trimmed, so a token the platform rotates, such as a Kubernetes projected token, is picked up. A file that is missing, cannot be read or is empty stops the command with exit code `2`. Both names set to different files stop it too.
* **Platform token from GitHub Actions.** Without the file, `sform` asks the runner for a new ID token before every exchange: `GET {ACTIONS_ID_TOKEN_REQUEST_URL}&audience={token endpoint, escaped}` (the runner's URL has a query already), with `ACTIONS_ID_TOKEN_REQUEST_TOKEN` as the bearer token. The request token goes on that request only, which follows no redirect, so it reaches no other host and never the token endpoint. A redirect, a `4xx` other than `408` and `429`, or an answer without a token ends with exit code `44` ("The GitHub Actions ID token request to {runner URL} was rejected with 403."); a network failure, a timeout, `408`, `429` or a `5xx`, after the retries, with `3`. Messages name the runner's URL without its query, never the request token.
* **The GUID rule.** When neither a token file nor `STORYTELLER_SUBJECT_TOKEN_TYPE` is set, the GitHub variables make a federated machine only when `STORYTELLER_CLIENT_ID` is a GUID, as every federated machine id is, and no client-credentials variable is set. Both GitHub variables are in every step of a job with `id-token: write`, which many jobs have for other reasons, and a missing GitHub secret expands to an empty `STORYTELLER_CLIENT_SECRET`, which counts as unset. So an AuthKit (`client_…`) or Keycloak (`42.sform.…`) client id without its secret is never exchanged. `STORYTELLER_CLIENT_ID` with neither a secret nor a platform token stops with exit code `2`, and the message names both ways. An Entra ID appId is a GUID too: when the exchange of such a job is refused, the message ends with "; the GitHub Actions token of this job was requested for the audience {audience}, which a rule of the machine must name exactly. For client credentials, set STORYTELLER_CLIENT_SECRET instead."
* **The audience.** `sform` asks GitHub for a token whose audience is the token endpoint it builds. The server compares the token's `aud` with the rule's audience ordinally, so the rule's audience must equal that endpoint byte for byte: the same base URL as `STORYTELLER_ENDPOINT` as it is written, and the organization and project in the same case. Use the machine's `TokenEndpoint` as the audience, and the `STORYTELLER_ENDPOINT` and `STORYTELLER_PROJECT` that `machine create` prints. A rule with another audience can still use a file that the job writes, but then the job renews the file itself. A projected Kubernetes token follows the same rule: its `audience` is the rule's.
* **Platform token from an Azure managed identity.** With `STORYTELLER_MANAGED_IDENTITY_RESOURCE` next to `STORYTELLER_CLIENT_ID` (any id), `sform` asks the managed identity of its host for a token for that resource before every exchange. The GitHub variables are then ignored.
  * **The request.** On App Service, Functions and Container Apps, which set `IDENTITY_ENDPOINT` and `IDENTITY_HEADER`: `GET {IDENTITY_ENDPOINT}?api-version=2019-08-01&resource={resource, escaped}` with the header `X-IDENTITY-HEADER`. Otherwise IMDS, on a virtual machine or a scale set: `GET http://169.254.169.254/metadata/identity/oauth2/token?api-version=2018-02-01&resource={resource, escaped}` with the header `Metadata: true`. `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` adds `&client_id=` for a user-assigned identity. The token is the `access_token` of the answer.
  * **The host's variables.** `sform` reads `IDENTITY_ENDPOINT` and `IDENTITY_HEADER` before every exchange, because the platform rotates the header. The header goes on that request only, which follows no redirect, and is never printed.
  * **No proxy.** The request never goes through a proxy, also not the one of `HTTP_PROXY`: the endpoint is on the host or its network, and over `http` a proxy would get the header. `NO_PROXY` needs no entry for it. The proxy still serves the token endpoint.
  * **The rule of `IDENTITY_ENDPOINT`.** `https`, or `http` to `localhost` or to an address literal that is loopback, link-local (`169.254.0.0/16`, `fe80::/10`) or private (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `fc00::/7`), with no user info; never `http` to a name that DNS resolves. The platform sets such an address: `127.0.0.1` on Windows App Service, `localhost` on Container Apps, a link-local address on Linux App Service. Another value stops the command with exit code `2`.
  * **Exit codes.** A redirect, a `4xx` other than `408` and `429`, or an answer without a token ends with exit code `44`; a host without a managed identity answers `400`. A network failure, a timeout, `408`, `429` or a `5xx`, after the retries, ends with `3`, and so do `404` and `410` of IMDS, which it answers while it is updating. The message names the endpoint without its query, and the resource, and asks: "Does the host have a managed identity, and is the resource the identifier URI of the Storyteller app registration (api://<appId>)?" While the circuit breaker is open, the message does not ask: it ends with the last failure, which can be the token endpoint's.
  * **Other Azure hosts.** On Service Fabric and Azure Arc the command stops with exit code `2`: their managed identity answers another protocol, which only code reaches (see [Federated credentials from code](#federated-credentials-from-code)).
  * **The audience** of the machine's rule is the app registration's, not the token endpoint, see [Azure managed identity](#azure-managed-identity).
* **Renewal.** The Storyteller token is kept in memory for the process, never on disk. It is reused until 60 seconds before it expires (after 14 minutes with the default 15-minute token), or until halfway through a token that lives less than two minutes; then `sform` gets a new platform token and exchanges again, so a long job keeps working. A renewal that fails before the token expires keeps the token until then. After a `401` of the API, `sform` exchanges once more and sends the request again, once; a burst of `401`s exchanges once. A second `401` ends with exit code `44`. A `403` is never retried, and neither is the `.zip` stream of `sform story import` nor a request that a redirect sent elsewhere.
* A command exchanges only for the project it has checked. `sform account ca`, whose endpoint is anonymous, never exchanges.
* A refused exchange (`400` or `401`, for example `invalid_request` or `invalid_scope`, but also `403`, `404`, a redirect or an answer without a bearer token) ends with exit code `44`. A `503 temporarily_unavailable` or another `5xx`, `408`, `429` or a network failure ends with `3`, after the retries.

Other platforms (AWS, Google Cloud, Vercel) have no built-in source: write their token to a file and set `STORYTELLER_TOKEN_FILE` next to `STORYTELLER_CLIENT_ID`, see [Setting up a platform](#setting-up-a-platform).

`STORYTELLER_CLIENT_ID` decides what `STORYTELLER_TOKEN_FILE` holds. Without it, the file holds a token the API accepts, which `sform` sends as it is; a Storyteller token that a job writes there expires after 15 minutes, and later calls fail with `401` unless the job renews the file. With it, the file holds a platform token, which the API never accepts: `sform` exchanges it for a Storyteller token and renews that token itself.

**Target project.** The first of these that is set wins:

1. `-p` on the command;
2. `STORYTELLER_PROJECT`;
3. the organization and project of `STORYTELLER_KEY`;
4. the project of the API key or the certificate.

The default project and view of the settings (`sform.settings.json`, see `sform account settings`) are never used for a machine, because they outlive the job on a self-hosted runner. A command without a project stops. So does a command whose target differs from the project of the API key or the certificate, whether `-p`, `STORYTELLER_PROJECT` or `STORYTELLER_KEY` names it: "The machine credentials in STORYTELLER_API_KEY belong to acme.billing, not acme.web." Client credentials, a token file and a `Federated` machine name no project, so they need `-p`, `STORYTELLER_PROJECT` or `STORYTELLER_KEY`. For a `Federated` machine the project also picks the token endpoint, so `-p` wins over the variables there too. The view comes from `-v`, then `STORYTELLER_VIEW`, then the view of `STORYTELLER_KEY` while the target is the project of the key, then `default`. `STORYTELLER_PROJECT` and `STORYTELLER_VIEW` also apply to a user sign-in, ahead of the default project and view of the settings.

`STORYTELLER_KEY` is the variable of the configuration provider, so a job whose application reads its configuration with the provider sets it once for both. A user sign-in never reads it. `STORYTELLER_PROJECT` wins over a key of another project, and the view of that key then does not apply. For a machine the key must be a full key, as the provider parses it (`FullKey`); any other value stops a command whose project the key would pick (no `-p` and no `STORYTELLER_PROJECT`) with exit code `2`: "STORYTELLER_KEY must be a full key, @{organization}.{project}.{view}.{annotation key}."

`sform account` checks the variables without a prompt. For client credentials it also gets the token, and for a token file it refuses a JWT whose `exp` has passed. For a `Federated` machine it needs `STORYTELLER_PROJECT` or `STORYTELLER_KEY` first (`sform account` has no `-p`; without them, exit code `43` and no request), and then exchanges at that project's token endpoint, asking GitHub or the managed identity for the platform token first when that is the source. It then prints the machine, the project, the API URL and the expiry of the token, which is the `exp` of a JWT. For a client-credentials or Storyteller token without `exp` it prints "Signed in; the expiry of the token is unknown."; for an API key, a certificate and a token file without `exp`, "The API checks the credentials on the first call." A line for each deprecated name that is set comes last. A federated machine in GitHub Actions:

```
Signed in as machine 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07 with workload identity federation (STORYTELLER_CLIENT_ID, ACTIONS_ID_TOKEN_REQUEST_URL, ACTIONS_ID_TOKEN_REQUEST_TOKEN).
Project acme.billing with default view.
API https://api.example.com/api
Token valid until 2026-10-18T14:15:00.0000000+00:00.
```

`sform account logout` has nothing to do for a machine. Account, access point, machine and shared certificate management need a user sign-in; the API answers `403` to a machine, in every build, also when it sets the description of a project (`PUT v1/access/points/{key}`), changes the settings of a project (`PUT` and `PATCH v1/{organization}/{project}/settings`) or lists projects (`GET v1/access/projects`). A machine with a read scope reads the settings of its project (`GET v1/{organization}/{project}/settings`).

| Exit code | Meaning |
|---|---|
| `0` | Signed in. |
| `2` | The variables are missing or invalid: two kinds at once, a canonical and a deprecated name with different values, a URL the rule refuses, `STORYTELLER_API_KEY=ApiKey`, a `STORYTELLER_PROJECT` or `STORYTELLER_KEY` in another format, or a client id outside AuthKit without `STORYTELLER_TOKEN_URL`. Or the target project is wrong. Or a certificate, token file or platform token file is missing, cannot be read or is empty, or the certificate does not load. Or the managed identity of the host is not one `sform` can ask. |
| `3` | A token request failed after its retries: the token endpoint, AuthKit discovery, the GitHub Actions runner or the managed identity endpoint answered `408`, `429` or `5xx` (IMDS also `404` or `410`, which it answers while it is updating), could not be reached, or gave no token within 100 seconds; a retry may help. |
| `43` | `sform account` only: no project is set. |
| `44` | The credentials were rejected: a token request answered with a `4xx` other than `408` and `429` (and other than `404` and `410` of IMDS), a redirect or no token (the token endpoint, for a `Federated` machine the exchange, AuthKit discovery, the GitHub Actions runner or the managed identity endpoint); the server does not sign in with AuthKit; the token file has expired; or the API answered `401`. A `403` the command does not handle itself ends the same way. When the server sent a message with the `403`, for example "This operation needs the scope Annotation.Manage, which the machine was not created with.", `sform` prints it and its `ErrorCode` instead of the general sentence, and no hint about the credentials. |

**Changes against the earlier machine sign-in.** `sform` signs a machine in through the SDK's credential since the [alignment with the provider contract](specs/2026-10-26%20Align%20the%20OpenAPI%20Document%20and%20sform%20with%20the%20Provider%20Contract.md) (API 0.10). Against the earlier `sform`:

1. `STORYTELLER_ENDPOINT`, `STORYTELLER_CLIENT_CERTIFICATE` and `STORYTELLER_CLIENT_CERTIFICATE_PASSWORD` are read; `STORYTELLER_API_URL`, `STORYTELLER_CERTIFICATE_FILE`, `STORYTELLER_CERTIFICATE_PASSWORD` and `STORYTELLER_SUBJECT_TOKEN_FILE` are deprecated, and `sform account` names them. `machine create` prints the canonical names.
2. `STORYTELLER_TOKEN_FILE` with `STORYTELLER_CLIENT_ID` is a `Federated` machine; it stopped with exit code `2`. A job that uses a bearer token file and still has `STORYTELLER_CLIENT_ID` set, for example left over from client credentials, now exchanges the file's content as a platform token instead of sending it; remove the client id from such a job. `STORYTELLER_API_KEY=ApiKey` is an error; it was sent as the key.
3. `STORYTELLER_KEY` is a target of a machine, after `-p` and `STORYTELLER_PROJECT`.
4. A URL with user info, an endpoint with a query or fragment, and `http` to a host named `loopback` are refused.
5. A `403`, `404` or redirect of the token endpoint, and a `2xx` without a bearer token, end with `44`; they ended with `3`. So do a redirect, a `4xx` or an answer without a token of the GitHub Actions runner.
6. AuthKit discovery asks the endpoint directly; `authentication.provider` and `auth.discovery.json` no longer affect a machine. A server without AuthKit, or an AuthKit domain that is not `https`, ends with `44`; it ended with `2`. An AuthKit domain with a path is refused with `44`; it was used. A `4xx` of discovery ends with `44`, a `5xx` or a network failure with `3`; both ended with `2`.
7. A token request has a 5-second attempt timeout and up to 3 retries; it was one attempt with the 100-second timeout of `HttpClient`, which is now the limit of the whole request.
8. A client-credentials token is renewed after a `401`, and the request sent again, once.
9. A token that lives less than two minutes is renewed halfway; a failed early renewal keeps the token.
10. `sform account` takes the expiry from the JWT `exp`, and says when it is unknown.
11. The messages about the variables are the SDK's, for example "Storyteller credential variables of different kinds are set: …".

A `Certificate` machine works where the deployment offers that kind; the hosted platform does not yet. The job writes the `.pfx` file from a secret under `$RUNNER_TEMP`:

```yaml
# GitHub Actions, Certificate machine: only where the deployment offers certificates
- run: printf '%s' "$CERTIFICATE" | base64 --decode > "$RUNNER_TEMP/storyteller.pfx"
  env:
    CERTIFICATE: ${{ secrets.STORYTELLER_CERTIFICATE_BASE64 }}
- run: dotnet tool install 42.Platform.Cli --global --prerelease
- run: sform account
  env:
    STORYTELLER_ENDPOINT: https://storyteller.example.com/api
    STORYTELLER_CLIENT_CERTIFICATE: ${{ runner.temp }}/storyteller.pfx
    STORYTELLER_CLIENT_CERTIFICATE_PASSWORD: ${{ secrets.STORYTELLER_CERTIFICATE_PASSWORD }}
- run: sform story config set sbt.northwind -i configuration/northwind.json
  env:
    STORYTELLER_ENDPOINT: https://storyteller.example.com/api
    STORYTELLER_CLIENT_CERTIFICATE: ${{ runner.temp }}/storyteller.pfx
    STORYTELLER_CLIENT_CERTIFICATE_PASSWORD: ${{ secrets.STORYTELLER_CERTIFICATE_PASSWORD }}
```

An API key or client credentials go into `env:` the same way, as `STORYTELLER_API_KEY: ${{ secrets.STORYTELLER_API_KEY }}`, or as `STORYTELLER_CLIENT_ID` and `STORYTELLER_CLIENT_SECRET`.

A `Federated` machine in GitHub Actions needs no secret and no file, and is the recommendation for GitHub Actions, also for a job that receives secrets (see **Secrets in CI** below). Its rule's audience is `https://api.example.com/api/v1/acme/billing/access/token`, the `TokenEndpoint` of the machine:

```yaml
# GitHub Actions, Federated machine
permissions:
  id-token: write
  contents: read

jobs:
  sync:
    runs-on: ubuntu-latest
    environment: production
    env:
      STORYTELLER_ENDPOINT: https://api.example.com/api
      STORYTELLER_PROJECT: acme.billing
      STORYTELLER_CLIENT_ID: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
    steps:
      - uses: actions/checkout@v4
      - run: dotnet tool install 42.Platform.Cli --global --prerelease
      - run: sform account
      - run: sform story config set sbt.northwind -i configuration/northwind.json
```

A job whose application reads its configuration with the provider can set `STORYTELLER_KEY: "@acme.billing.production.sbt.northwind"` instead of `STORYTELLER_PROJECT` (quoted, because YAML reserves `@`). `sform` then works on `acme.billing` with the `production` view, and the provider reads that key.

A step can also read a configuration into the job. `sform story config export <key> --github-env --prefix APP_` reads the resolved and the effective configuration, writes `::add-mask::` for the values that bindings produced, and only then appends the resolved values to `GITHUB_ENV`, where every later step finds them (see [Export to GitHub Actions](https://42for.net/cli/sform#export-to-github-actions)):

```yaml
      - run: sform story config export exe.northwind.invoicing.production --github-env --prefix APP_
      - run: ./deploy.sh   # reads APP_DB__HOST, APP_DB__PASSWORD, …
```

A step that starts one program needs no variables in the job: `sform run exe.northwind.invoicing.production -- ./deploy.sh` gives the values to that program alone, and refuses to start it without its secrets (see [Start an app with its configuration](https://42for.net/cli/sform#start-an-app-with-its-configuration)). It masks nothing, so a value that the program prints is in the log.

`sform story config export` and `sform run` are newer than the `sform` on NuGet, which `--prerelease` installs in the jobs above and which ends such a step as an unrecognized argument. Until a release has it, install a `sform` packed from the repository, as [Until sform is published](https://42for.net/cli/github-action#until-sform-is-published) shows.

**Secrets in CI.** A job that receives secret values, such as a resolved configuration with secret bindings, needs a machine with `Secrets.Read`. By default, every kind of machine gets the secrets of its project, so choose by what the job can keep:

* **Recommended: a `Federated` machine** (GitHub OIDC), as in the second example. It needs no stored secret, only `permissions: id-token: write` and the machine id, a GUID, in `STORYTELLER_CLIENT_ID`. [GitHub Actions](#github-actions) shows the issuer and the rule.
* **Simple: an API key**, or client credentials. The key is a secret of the repository; whoever copies it can use it until the machine is reset or deleted.
* **A `Certificate` machine**, as in the first example, where the deployment offers that kind: its API sits behind a front end that forwards the client certificate (`MachineAuth:IsCertificateHeaderFromClientAllowed`, see **Certificates** above). **A `Certificate` machine for CI** below shows the setup.

An Administrator can give the secrets of a project only to federated machines, to machines with a certificate, or to both (`sform story kv policy set --secrets-for federated`), so that a copied API key reads none (see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)). The setting holds for every machine of the project, not only the machine of the job.

When the setting leaves out a machine that has `Secrets.Read`, the API withholds the secret values and answers every resolved read that succeeds with `X-2S-Secrets-Withheld: federation-required` or `mtls-required`, whatever the configuration holds. A withheld secret inside an interpolation, a math expression or an argument of a function fails the read instead, with `422` and without the header. `sform story config export` stops with exit code `2` and writes nothing in both cases, and so it does for the expressions of secret bindings that a machine without `Secrets.Read` gets. Such a job needs a machine of a kind that gets the secrets, or a machine without `Secrets.Read` and a configuration without secret bindings.

**A `Certificate` machine for CI.** `machine create` without `-k` creates the default kind of the project, and a project that never stored a [machine authentication policy](#machine-authentication-policy) enables only `MachineAuth:DefaultCredentialKind`, `ApiKey` by default. So an Administrator enables `Certificate` first. `machine-auth -k` sets the whole policy: it names the kinds the project enables already, the default kind first, then `certificate`, and `-l` when the project has a certificate lifetime of its own. A user with `ContributorWithSecrets` then creates the machine with `-k certificate`. `machine create` prints the password of the certificate once; the repository keeps it as the secret `STORYTELLER_CERTIFICATE_PASSWORD`, and the file, in base64 on one line, as `STORYTELLER_CERTIFICATE_BASE64`:

```bash
sform account machine machine-auth                              # the enabled kinds, the default kind and the lifetime
sform account machine machine-auth -k api-key -k certificate    # the kinds it printed, and certificate
sform account machine create -r --scope secrets-read -k certificate -o storyteller.pfx
base64 -w0 storyteller.pfx | gh secret set STORYTELLER_CERTIFICATE_BASE64
gh secret set STORYTELLER_CERTIFICATE_PASSWORD                  # paste the password that machine create printed
rm storyteller.pfx
```

The certificate expires after the lifetime of the machine: the `-l` of `machine create`, or else the project's default lifetime, clamped to the deployment's minimum and maximum. Before then, the two secrets need a new certificate and its password.

The [GitHub Action](https://42for.net/cli/github-action) (`src/Platform/GitHubAction`, see its [README](../../../src/Platform/GitHubAction/README.md)) installs an exact `sform` and runs this read in one step. It takes no credential as an input: `sform` reads the `STORYTELLER_*` variables of the job, and a `Federated` machine may name its id in the `client-id` input instead of `STORYTELLER_CLIENT_ID`. The same secret-delivery rules apply.

In Kubernetes, the pod projects a service account token whose `audience` is the same `TokenEndpoint`, and names its file:

```yaml
# Kubernetes, Federated machine
spec:
  serviceAccountName: billing-sync
  containers:
    - name: sync
      env:
        - name: STORYTELLER_ENDPOINT
          value: https://api.example.com/api
        - name: STORYTELLER_PROJECT
          value: acme.billing
        - name: STORYTELLER_CLIENT_ID
          value: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
        - name: STORYTELLER_TOKEN_FILE
          value: /var/run/secrets/storyteller/token
      volumeMounts:
        - name: storyteller-token
          mountPath: /var/run/secrets/storyteller
          readOnly: true
  volumes:
    - name: storyteller-token
      projected:
        sources:
          - serviceAccountToken:
              path: token
              audience: https://api.example.com/api/v1/acme/billing/access/token
              expirationSeconds: 3600
```

## Signing in through the MCP server

The [MCP server](mcp.md) acts for the person signed in to an AI assistant, under any of the three providers. The person signs in to the MCP server with the deployment's provider, and the MCP server validates that token for itself. It never forwards the token to the API: that would be the token passthrough the MCP authorization specification forbids, and the API refuses such a token (see [Storyteller user tokens](#storyteller-user-tokens)). Instead, the MCP server exchanges it at the API's [user token exchange](#user-token-exchange) for a short-lived Storyteller user token that names the person and the MCP server as its actor, and calls the API with that token.

- The API treats the call as the person's: their account, their roles, `User.Impersonation`. The [audit actor](audit-stamps.md#the-actor) is the account, with its name, the actor id in `Via` and the person's client app in `ViaClient`: a change Ada makes through the MCP server from Claude records Ada, via `mcp`, with Claude's client id.
- The person needs a Storyteller account first: a sign-in without an account is refused with "No Storyteller account exists for this sign-in. Register once with sform or the admin UI."
- The API trusts the MCP server only as an actor of `Auth:TokenExchange:Actors`, and only with tokens issued to it: their `aud` must be one of the actor's `SubjectAudiences`. The MCP server logs the values to list once at start: "The API's Auth:TokenExchange:Actors entry 'mcp' must list these SubjectAudiences: …".
- An actor gets `NoSecretReveal` unless it sets `AllowSecrets`, so by default the API refuses every secret read through the MCP server, whatever the person's role, and the MCP server hides its secret tools (see [Restrictions of actors](#restrictions-of-actors)).
- A client app outside the actor's `TrustedClientIds` also gets the actor's `UntrustedClientRestrictions`; production gives every such app `ReadOnly` and `NoSecretReveal`, so it reads only, and the MCP server hides its write tools (see [Client apps of the exchange](#client-apps-of-the-exchange)). With `ReadOnlyWithoutConsent` in place of `ReadOnly`, such an app also writes where the person allows it (see [Write consents](access.md#write-consents)).
- The Storyteller user token carries the time of the person's sign-in at the MCP client, so the [step-up](#recent-sign-in-step-up) judges it as for a direct call: once the window has passed, secret writes and machine credentials through the MCP server answer `401 StepUpRequired`.
- `Mcp:Provider` names the same provider as `Auth:Provider`.

| Provider | The person signs in to the MCP server at | What the API needs |
| --- | --- | --- |
| `EntraId` | The MCP server's app registration in the tenant `Mcp:Authentication:TenantId` | Both audiences of the MCP server in the actor's `SubjectAudiences`, and an `Auth:TenantId` that admits its tenant; see below. |
| `AuthKit` | The AuthKit domain | The AuthKit domain issues the tokens. Unless it is `Auth:AuthKit:Issuer`, list it in `Auth:TokenExchange:AdditionalIssuers` with the key set `{AuthKitDomain}/oauth2/jwks`. |
| `Keycloak` | The realm `Auth:Keycloak:Issuer` | The MCP clients' tokens need an audience mapper that adds the audience the MCP server accepts. The actor's `AllowedClientIds`, not `Auth:Keycloak:AllowedClientIds`, decides which clients may sign in to it; empty, any client of the realm, under the actor's [client policy](#client-apps-of-the-exchange). |

Under Entra ID:

- The MCP server accepts tokens with its App ID URI (v1 tokens) or its client ID (v2 tokens) as `aud`, so the actor's `SubjectAudiences` list both.
- `Auth:TenantId` must admit the MCP server's tenant: its GUID, a verified domain of it, or `common` or `organizations` (see [Subject tokens](#subject-tokens)).
- The MCP server serves one tenant, so a B2B guest of that tenant reaches the account of its guest object there, `{tid}:{oid}` of that tenant (see [MCP Server](mcp.md#entra-id)).

The settings of the MCP server, its sign-in per provider and its actor credential are described in [MCP Server](mcp.md).

## Recent sign-in (step-up)

A valid session is not enough for what an attacker wants most: secret values, roles and machine credentials. For these operations the API also needs a recent sign-in of the user ([RFC 9470](https://www.rfc-editor.org/rfc/rfc9470)): the [`auth_time`](#the-time-of-the-sign-in) of the token must be at most `Auth:StepUp:MaxAge` old, 10 minutes by default. A refresh of the token keeps `auth_time`, so a refresh token taken from a browser, or a long-lived session of `sform` or the MCP server, no longer reaches them once the window has passed. Everything else keeps working with the session. Machines are never affected.

### Settings of the step-up

| Key | Default | Notes |
| --- | --- | --- |
| `Auth:StepUp:Enabled` (`Auth__StepUp__Enabled`) | on under AuthKit; off under Entra ID and Keycloak; off in Debug builds | `true` turns the step-up on for any provider and build, `false` turns it off. On, a user token without `auth_time` never counts as a recent sign-in: under Entra ID that is every user, unless their access tokens carry it. |
| `Auth:StepUp:MaxAge` (`Auth__StepUp__MaxAge`) | `00:10:00` | The oldest sign-in that still counts, as a `TimeSpan` from `00:01:00` to 24 hours (`1.00:00:00`), in whole seconds. It binds as `[d.]hh:mm:ss`, so a bare `600` is 600 days and `24:00:00` is 24 days; the host then does not start, and the message names the format. |

Both are bound and checked at start. The defaults follow what the provider's tokens carry and what its clients can do:

- **AuthKit** is on: every access token carries `auth_time`, and the admin UI asks AuthKit for a new sign-in with `max_age`.
- **Entra ID** is off: its access tokens carry no `auth_time` by default (the API registration can add it as an optional claim). Its own step-up is Conditional Access with authentication contexts, which the API does not use.
- **Keycloak** is off: its access tokens carry `auth_time`, but no client of the platform signs in with Keycloak yet, so none could ask for a new sign-in.
- **Debug builds** (`DEV_AUTH`) leave it off whatever the provider, as they skip the other checks of users. A set `Enabled` decides in every build, so a local API can try the step-up against AuthKit staging; with `true`, a request without a token, which a Debug build serves, has no sign-in to count either.

The [discovery endpoint](#discovery-endpoint) publishes the outcome for this build and provider as `"StepUp": { "Enabled": true, "MaxAge": 600 }`, the window in seconds, so clients can show it and tell a stale session before they call.

The deployment sets both through optional Bicep parameters, `stepUpEnabled` and `stepUpMaxAgeSeconds` (60 to 86400, which the build checks; [`src/Platform/Deployment`](../../../src/Platform/Deployment/README.md#parameters)), so a changed window, or the escape hatch `false`, survives the next run of the templates.

### What needs a recent sign-in

| Operation of a user | Without a recent sign-in |
| --- | --- |
| A reveal of a key/value or of one of its versions (`reveal=true`), and a diff of a secret's versions | `401 StepUpRequired` for a secret; a public pair is answered |
| An export of key/values with secrets | `401 StepUpRequired`; an export without secrets is answered |
| A set, delete or import of a secret, a change to or from a secret level, and a protect | `401 StepUpRequired` for a secret key or item; public writes are answered |
| A restore or purge of key/values | `200`; each secret key it could not write gets the outcome `Forbidden` with `ErrorCode` `StepUpRequired` and the message of the step-up |
| A resolved configuration | `200` without the secrets: secret bindings stay unresolved, and the response carries `X-2S-Secrets-Withheld: step-up-required` (see [Headers](inheritance.md#headers)) |
| A grant or revoke of a role (`POST v1/access/grant`, `POST v1/access/revoke`), a member's role change, the removal of another member, and a new invitation | `401 StepUpRequired` |
| Creating or resetting a machine, replacing its federation rules, replacing a [trusted issuer](#trusted-issuers), and issuing a shared certificate | `401 StepUpRequired` |
| Adding or changing a recipient of client-encrypted key/values | `401 StepUpRequired` |
| A delete, restore or purge of an organization, a project or a view ([Deletion](access.md#deletion)) | `401 StepUpRequired` |
| Allowing a client app to write in a project (`POST v1/access/write-consents/approve`, [Write consents](access.md#write-consents)) | `401 StepUpRequired` |

The operations that answer the `401` are listed in `OperationAccess.StepUp` (`Api.Functions/src/OpenApi/`), and the OpenAPI document gives their `401` the `ErrorResponse` and the `WWW-Authenticate` header. They give out or change what reads secrets or holds a credential, let a client app write, or remove a whole organization, project or view, which cannot be undone once it is purged; a restore needs it too, as it gives the target's access back. The reads of a deletion (the preview, a deletion, the open deletions, the deleted views) need none. Everything else needs no recent sign-in: reads without secret values, leaving an access point, deleting a machine, a trusted issuer or a shared certificate, creating a trusted issuer, resending, revoking, accepting and declining invitations, the machine authentication policy, the key/value policy, creating accounts and projects, and asking for a write consent, looking its code up, listing the consents and revoking one.

The order of the checks:

- **What a new sign-in cannot fix comes first:** a machine on a route for users only, the role checks of the route, the [restriction of the actor](#restrictions-of-actors), a bad body, and what the handler has already read: a machine that does not exist (`404`, for a reset and new federation rules) or is not `Federated` (`400 MachineNotFederated`), a changed `Issuer` of a trusted issuer (`400 InvalidFederation`), and a shared certificate of a project that does not enable `CertificateAndApiKey` (`400 MachineAccessNotSupported`). So a person without the role gets `403`, as before.
- **A delete, restore or purge of an organization, a project or a view** checks the user, the actor (any actor gets `403 ActorRestricted`), the role, the exhibition and the view `default` (`409`), and the typed name (`400 ConfirmationRequired`) before the sign-in, so only a request that would otherwise go through asks for a new sign-in ([Deletion](access.md#who-may)).
- **Allowing a client app to write** checks the user, the actor (any actor gets `403 ActorRestricted`), the body, the code (`404 WriteConsentRequestNotFound`) and the role before the sign-in. The code stays valid, so the person signs in again and repeats the request ([Routes of the write consents](access.md#routes-of-the-write-consents)).
- **The role checks inside the service come after it.** Grant, revoke, a member's role change, the removal of a member and a new invitation check the role in the service, and a new invitation also its email, role and validity there, so a person without the role (or with such a bad invitation) whose sign-in is old gets `401` first, and `403` (or `400`) after signing in again. The admin UI offers these actions only to the roles that may use them, and asks for the sign-in before their dialogs open.
- **Secret rights are withheld only where the role gives them.** A user below `ContributorWithSecrets` gets `403 AccessDenied` and no header, whatever the time of the sign-in.
- **The actor wins for reads.** Through an actor under `NoSecretReveal`, a secret read answers `403 ActorRestricted` and a resolved configuration `actor-restricted`, because a new sign-in would not lift the restriction. Writes through the actor are judged by the step-up, unless the token is `ReadOnly`: then every write answers `403 ActorReadOnly` before the role checks and the step-up. Under `ReadOnlyWithoutConsent` a write without a consent of the person is refused at the same place, and one that writes a secret never answers `401`, because no consent covers it.

### The step-up answer

```http
HTTP/1.1 401 Unauthorized
WWW-Authenticate: Bearer error="insufficient_user_authentication", error_description="A recent sign-in is required", max_age="600"
Content-Type: application/json; charset=utf-8

{ "Message": "This operation needs a recent sign-in: sign in again, then repeat it. A sign-in counts for 10 minutes.",
  "ErrorCode": "StepUpRequired", "Details": { "MaxAge": 600 } }
```

- The header is the challenge of RFC 9470 (Figure 3), and `max_age` is the window in whole seconds.
- A browser on another origin cannot read the header, because the Function App's CORS settings cannot expose one ([CORS for browser clients](#cors-for-browser-clients)), so the body repeats the window as `Details.MaxAge`.
- The message writes the window out, in seconds, minutes or hours.
- Every other `401` keeps no body and no `WWW-Authenticate` header (see [401 and 403](#401-and-403)).
- A refresh of the token does not help, as it keeps `auth_time`. The client signs the person in again, with `max_age` where it can, and repeats the request.
- The API logs it as the warning `Request rejected with 401 (StepUpRequired)`. It is a client error, so Sentry gets no event.

### Who is judged

`BearerAuthenticationMiddleware` judges the sign-in once per request, for every user: a provider token, a token that a Debug build decodes, and a [Storyteller user token](#storyteller-user-tokens). The handlers read that judgement.

- **The window.** A sign-in counts when `auth_time` is at most `MaxAge` old and at most 5 minutes in the future, the clock skew allowed to the provider. A missing or unreadable `auth_time`, or one further in the future, is no recent sign-in.
- **Impersonation.** A token with an `act` claim, a WorkOS impersonation, is never recent, whatever its `auth_time`: the sign-in is the impersonator's.
- **Actors.** A Storyteller user token carries the person's `auth_time` from its subject token, so a call through the MCP server is judged by the person's sign-in at the MCP client. Its actor and client app stay in the delegation, never in the claims.
- **Machines** are never judged: API keys, certificates, client credentials and federated tokens have no sign-in. Their secret rights follow their scopes and [the machines that get the secrets of the project](key-values.md#only-these-machines-get-secrets) only.
- **Delegated tokens of another application.** Under Entra ID, a token of a person issued to another client application (its `azp` is not `Auth:ClientId`, for example an on-behalf-of token) is a machine with that application's id, not the person (see [Entra ID settings](#entra-id-settings)). It is not judged either, and it gets no right of the person's role: only what a registered machine of that id has, and nothing without one.

### The clients

- **Admin UI.** A step-up answer, and every item of a bulk result with `StepUpRequired`, opens one dialog, **Confirm it's you**, however many requests failed. Confirming signs the person in again with `max_age=0`, a forced authentication, and returns to the page: its reads run again, and a reveal that failed is repeated once. A write is never replayed, so the person repeats it. Before the person types what the redirect would lose, such as a new secret value, the UI compares the token's `auth_time` with `StepUp.MaxAge` and asks first. See the [admin UI's README](../../../src/Platform/ui.admin/README.md).
- **`sform`.** It prints the step-up message, the error code and a hint, and ends with exit code `44`. The device flow takes no `max_age`, and a device code approved in a browser that is still signed in to AuthKit may not count as a new sign-in. So sign out in the browser first (the admin UI's **Sign out** ends the WorkOS session), run `sform account logout` and `sform account`, approve the new code (in a private window if the browser is still signed in), and repeat the command. `sform story config <key> -r` and `sform story config export` name the remedy of each withheld reason, a new sign-in for `step-up-required`.
- **MCP server.** MCP clients sign in at the provider themselves and cannot send `max_age`, and a reconnect that reuses the person's browser session keeps the old `auth_time`. The tool tells the assistant so: the person signs out at the identity provider first (under AuthKit, **Sign out** in the admin UI), then reconnects the MCP server in the client and retries, or makes the change in the admin UI (see [MCP Server](mcp.md#a-recent-sign-in)).
- **SDKs.** `IsStepUpRequired(out maxAge)` of the C# SDK tells the step-up from every other `401` of an `ApiException`, with the window from the header or the body ([its readme](../../../src/Platform/Storyteller/Sdk.NSwag/README.md#step-up)). The TypeScript SDK neither refreshes nor retries a step-up `401`, calls `onStepUpRequired`, and has `isStepUpRequired` and `stepUpMaxAge` ([its README](../../../src/Platform/Storyteller/sdk.typescript/README.md#step-up-a-recent-sign-in)).

### Rollout of the step-up

- **The admin UI goes out with the API, or first.** An admin UI from before the step-up answers the `401` with a plain sign-in redirect, which AuthKit completes with the existing session and the old `auth_time`: the person never gets through.
- **Older `sform` versions** print their general refusal of a `401` ("You are not authorized to execute the command or you don't have access to requested resources."). The remedy is the same.
- **The escape hatch.** `Auth:StepUp:Enabled` `false` turns the step-up off when a client cannot satisfy it. `MaxAge` can change any time.

### Limits of the step-up

- **A recent sign-in, not MFA.** `auth_time` says when the person signed in, not how. WorkOS enforces MFA, and the API cannot check it (see [MFA policy](#mfa-policy)).
- **Code in the admin UI's origin.** For SSO users, and for anyone whose identity provider still has a session, the step-up protects against a token taken out of the browser, not against code that runs in the admin UI's origin: such code can start the `max_age` sign-in itself, and an identity provider with a live session may complete it without asking.
- **The device code.** Whether WorkOS counts the approval of a device code in a browser that is still signed in as an active authentication is not documented, and it is not verified yet. If it does, code that controls the browser gets a fresh `sform` session through the device flow, around the step-up.
- **Not guarded, an accepted risk.** The key/value policy and the machine authentication policy need no recent sign-in, although they widen what existing machine credentials can do: an Administrator with an old sign-in can give the secrets of the project to more kinds of machines, or enable a credential kind again, which brings back the machines of that kind. Using either needs a machine credential that is already out; a later change may guard both.

## MFA policy

MFA is required in the production WorkOS environment for every sign-in without SSO.

- **Sign-ins without SSO.** Production signs in with Magic Auth today, and passwords are off there. The WorkOS setting **Required** makes every user enrol a factor (TOTP) and asks for it at sign-in. Passkey and social sign-ins, which production does not offer, skip the challenge too: turning one on needs this policy reviewed.
- **SSO.** SSO sign-ins skip the WorkOS challenge: the customer's identity provider is responsible for the MFA of its users.
- **What the API proves.** `auth_time` proves a recent sign-in, not MFA. WorkOS returns the authentication method at sign-in, not in the access token, so the API cannot tell a sign-in with MFA from one without. WorkOS enforces MFA, and the [step-up](#recent-sign-in-step-up) makes the sensitive operations need a sign-in that went through it.
- **The state.** MFA is **Required** in the production environment since 2026-11-17 (Authentication → Features in the WorkOS dashboard; [AuthKit dashboard setup](#authkit-dashboard-setup), and step 13 of the [cookbook](../Deployment/cookbook-azure-production.md#13-workos-production)): every Magic Auth user enrols a factor at the next sign-in. Staging stays without MFA, so the automation pools sign in with passwords.
- **ISO 27001.** The ISO 27001 notes are kept outside the repository. They must record this policy and the day MFA was turned on in production.

## User token exchange

An **actor**, such as the [MCP server](mcp.md), exchanges a person's token of the deployment's identity provider for a short-lived **Storyteller user token** ([RFC 8693](https://www.rfc-editor.org/rfc/rfc8693)). The token names the person (`sub`, the [account id](#account-ids)), the actor (`act`) and the client app the person signed in to the actor with (`subject_client_id`). The API treats a call with it as the person's, acting through the actor: the person's role decides, the [restrictions](#restrictions-of-actors) of the actor and of the [client app](#client-apps-of-the-exchange) narrow it, and the audit names all three.

```
person ──(1) signs in to the actor with the deployment's provider, in a client app──▶ actor
actor ──(2) subject_token (issued to the actor), client_id and the actor's proof──▶ POST v1/access/token
                                                                                    │ the actor and its proof
                                                                                    │ the subject token: the provider's rules, aud = one of the actor's SubjectAudiences
                                                                                    │ the client app: AllowedClientIds, DeniedClientIds
                                                                                    │ the person's account
actor ◀─(3) Storyteller user token (at+jwt, act, subject_client_id, restrictions)───┘
actor ──(4) Authorization: Bearer <storyteller user token>──▶ the API, as the person
```

An actor is not a machine: it has no project, role or scope of its own, and it can only act for a person. Its proof gets nothing without a person's token issued to it, and such a token gets nothing without the proof. Actors are deployment settings, so only operators add them. The exchange never creates accounts: the person registers once, with `sform`, the admin UI or `POST v1/access/account`.

The exchange is off by default. To turn it on:

1. Add the actor to `Auth:TokenExchange:Actors`, with its proof and the audiences of the tokens issued to it, and set `Auth:TokenExchange:Enabled` to `true` (see [Configuration of the exchange](#configuration-of-the-exchange)).
2. Under AuthKit, list the issuer of the tokens people sign in to the actor with in `Auth:TokenExchange:AdditionalIssuers`, unless it is `Auth:AuthKit:Issuer`.
3. For an actor that proves itself with a client assertion, set `MachineAuth:Federation:PublicBaseUrl`.
4. Configure the actor. For the MCP server, see [MCP Server](mcp.md).

The exchange shares the issuer, the audience and the signing key of Storyteller tokens with federated machines, and with them the [`MachineAuth:Federation` settings](#configuration). `Program.cs` registers it with `services.AddUserTokenExchange(context.Configuration)`, after `AddFederatedMachineAccess` and the user provider, which checks the subject tokens.

### Actors and their proof

An exchange names its actor with `client_id`, compared exactly (case-sensitive) with the actor's `Id`, and carries exactly one proof: the one the actor's settings name. Another proof is refused, even a valid one.

**Workload identity** (`Authentication:WorkloadIdentity`). The actor sends `actor_token`, a token of its platform identity (an Azure managed identity, a Kubernetes service account, a GitHub Actions OIDC token), with `actor_token_type` `urn:ietf:params:oauth:token-type:jwt` or `…:access_token`. No secret is stored anywhere.

- The token's `iss` must equal `WorkloadIdentity:Issuer` exactly. A token of another issuer fetches no keys.
- The keys come from the issuer's discovery document (`{Issuer}/.well-known/openid-configuration`) or from `WorkloadIdentity:JwksUri`, under the URL and network rules of [trusted issuers](#trusted-issuers). The token needs a `kid`, and a signature with one of the algorithms of the machine exchange (RS256 to ES512, never `none` or HS*).
- `aud` must contain `WorkloadIdentity:Audience`, and `sub` must equal `WorkloadIdentity:Subject`.
- `exp` and `iat` are required, with `ClockSkewSeconds`. The lifetime (`exp - iat`) is not limited, because managed identity tokens live about a day; the age is: a token issued more than `Auth:TokenExchange:MaxActorTokenAgeMinutes` ago (25 hours by default) is refused, whatever its `exp`. A managed identity token lives 86,700 seconds from its `iat` (see [Azure managed identity](#azure-managed-identity)), and the identity endpoint may hand out its cached token until its `exp`, so the default takes it until then.

For an Azure managed identity, the token's version follows the `requestedAccessTokenVersion` of the app registration it is requested for, and `Issuer` and `Audience` must be the pair of that version, exactly as the token carries them:

| Version | `Issuer` | `Audience` |
| --- | --- | --- |
| 1 (the default) | `https://sts.windows.net/{tid}/`, with the trailing `/` | The App ID URI as requested, for example `api://storyteller-token-exchange` |
| 2 | `https://login.microsoftonline.com/{tid}/v2.0` | The application's client ID, a GUID, never its App ID URI |

A v2 issuer with an `Audience` that is not a GUID stops the host at start, because no token could match. With the v1 issuer, `JwksUri` may name `https://login.microsoftonline.com/{tid}/discovery/keys` instead of discovery. An `Audience` that belongs to another service stops the host too: `api://AzureADTokenExchange`, whose tokens sign in to every application that trusts the identity, and the other audiences of AWS, Kubernetes, Google, GitHub, Vercel and Azure services that [federation rules](#federation-rules) refuse, such as `sts.amazonaws.com` or `https://management.azure.com`. Use an audience only Storyteller accepts.

**Client assertion** (`Authentication:ClientAssertion`). The actor signs an [RFC 7523](https://www.rfc-editor.org/rfc/rfc7523) `client_assertion` (`private_key_jwt`) and sends it with `client_assertion_type` `urn:ietf:params:oauth:client-assertion-type:jwt-bearer`.

- The keys come only from `ClientAssertion:JwksUri`, under the same URL rules, for example `https://mcp.example.com/.well-known/jwks.json`, which the MCP server publishes.
- `iss` and `sub` must be the actor id.
- `aud` must be the token endpoint `{MachineAuth:Federation:PublicBaseUrl}/v1/access/token`, which the [metadata](#discovery-of-the-issuer) publishes, or `MachineAuth:Federation:Issuer`, byte for byte. So an actor with a client assertion needs `PublicBaseUrl`, or the host does not start. The MCP server signs for `{Storyteller:BaseUrl}/v1/access/token` unless `Mcp:Actor:ClientAssertionKey:Audience` names another, so its base URL must then equal `PublicBaseUrl` exactly.
- `exp` is required, and the assertion lives at most 60 seconds (`exp - iat`, or the time left when it has no `iat`). The short life bounds the time in which an assertion that one instance recorded could be replayed on another.
- `jti` is required and accepted once. Each instance records it until the assertion expires, for up to 50,000 assertions; while the record is full, assertions are refused.

**Client secret** (`Authentication:ClientSecretHash`). For local development only: the actor posts `client_secret` (`client_secret_post`), and the API compares its SHA-256 hash with `ClientSecretHash` in constant time. It is accepted only in the `Development` host environment: elsewhere the host does not start, and the exchange refuses the secret too.

A refused actor answers `400 invalid_client` with "The actor is not known or its proof is not valid.", so an unknown actor and a bad proof look alike; the reason is logged. A request with no proof answers the same. A request without `client_id`, with two proofs, with a token type but not its token (or the reverse), or with an unsupported `actor_token_type` or `client_assertion_type` answers `invalid_request`. When the keys of the actor's issuer cannot be fetched, or its token names a `kid` the issuer has not published, the exchange answers `503`, as the [machine exchange](#trusted-issuers) does.

### The user token endpoint

`POST v1/access/token` is anonymous: the subject token and the actor's proof are the credentials. Send the request without `Authorization`: a bearer header is checked before any endpoint runs, and a request with any `Authorization` header is refused with `invalid_request`. The body is `application/x-www-form-urlencoded` (a `charset` parameter is allowed), at most 64 KiB, because it carries two JWTs.

| Parameter | Rule |
| --- | --- |
| `grant_type` | Required: `urn:ietf:params:oauth:grant-type:token-exchange`. Anything else answers `unsupported_grant_type`. |
| `subject_token` | Required: the person's token, issued to the actor, a JWT of at most `MaxSubjectTokenBytes` (16 KiB). |
| `subject_token_type` | Required: `urn:ietf:params:oauth:token-type:access_token` or `…:jwt`; anything else answers `invalid_request`. |
| `client_id` | Required: the actor's `Id`, also with a client assertion. |
| `actor_token`, `actor_token_type` | The proof of a `WorkloadIdentity` actor: its platform token, of type `urn:ietf:params:oauth:token-type:jwt` or `…:access_token`. Each needs the other. |
| `client_assertion`, `client_assertion_type` | The proof of a `ClientAssertion` actor, of type `urn:ietf:params:oauth:client-assertion-type:jwt-bearer`. Each needs the other. |
| `client_secret` | The proof of a `ClientSecretHash` actor, in the `Development` environment only. |
| `audience`, `resource` | Optional and repeatable. Every value must equal `MachineAuth:Federation:Audience`, otherwise `invalid_target`. They name the Storyteller token's audience, not the subject token's; leave them out. |
| `scope` | Optional: scopes separated by single spaces. The token gets those of them that are among the actor's `Scopes`, and the others are dropped and logged by name at `Information`; without it, the token gets all of the actor's. The result must contain `User.Impersonation`, otherwise `invalid_scope`. |
| `requested_token_type` | Optional: only `urn:ietf:params:oauth:token-type:access_token`; anything else answers `invalid_request`. |

Any other parameter given twice answers `invalid_request`. A parameter with an empty value counts as absent.

The checks run in this order, and only an authenticated actor gets its subject token verified:

1. The request: no `Authorization` header, the content type, the body size, and no repeated parameter.
2. The exchange must be on (`Auth:TokenExchange:Enabled`).
3. The parameters: `grant_type`, `subject_token` and its type, `requested_token_type`, `audience` and `resource`, and the syntax of `scope`.
4. The actor and its [proof](#actors-and-their-proof).
5. The subject token: at most `MaxSubjectTokenBytes`, a valid user token of the deployment's provider ([Subject tokens](#subject-tokens)) whose `aud` is one of the actor's `SubjectAudiences`, issued to one of its `AllowedClientIds`, without `act`, and not expiring within 5 seconds. Its client id, when it names one, must be 1 to 256 printable ASCII characters.
6. The client app: not in `DeniedClientIds` ([Client apps of the exchange](#client-apps-of-the-exchange)). The check comes before the account, so a blocked client learns nothing about it.
7. The account: the [account id](#account-ids) of the subject token must name an existing account. The exchange never creates one.
8. The replay limit: at most `MaxExchangesPerSubjectTokenPerMinute` exchanges of the subject token by the actor. A sign-in without an account is not counted.
9. The scope.
10. A [Storyteller user token](#storyteller-user-tokens) is issued, with the restrictions of the actor and, for a client app outside its `TrustedClientIds`, its `UntrustedClientRestrictions`. An exchange writes nothing.

Each refusal has a fixed `error_description`, and the reason is logged without tokens. Responses carry `Content-Type: application/json; charset=utf-8`, `Cache-Control: no-store` and `Pragma: no-cache`. Property names are the snake_case names of OAuth, and errors are OAuth error bodies, not `ErrorResponse`. `restrictions` is not an RFC 8693 member: it lists the restrictions the token carries, `ReadOnly` included, an empty array when there are none, so the actor can adapt (the MCP server hides its secret tools under `NoSecretReveal` and its write tools under `ReadOnly`; under `ReadOnlyWithoutConsent` see [its write consent](mcp.md#write-consent)).

```json
200 { "access_token": "eyJ…", "issued_token_type": "urn:ietf:params:oauth:token-type:access_token",
      "token_type": "Bearer", "expires_in": 600, "scope": "User.Impersonation", "restrictions": [ "NoSecretReveal" ] }
400 { "error": "invalid_grant", "error_description": "No Storyteller account exists for this sign-in. Register once with sform or the admin UI." }
503 { "error": "temporarily_unavailable", "error_description": "The keys to verify the request could not be retrieved." }
```

| Status | `error` | When |
| --- | --- | --- |
| `400` | `invalid_request` | A malformed request: an `Authorization` header, another content type, a body over 64 KiB, a parameter given twice, a missing `grant_type`, `subject_token`, `subject_token_type` or `client_id`, an unsupported `subject_token_type` or `requested_token_type`, or a malformed proof. The description names the problem, for example "The parameter subject_token is missing." |
| `400` | `invalid_client` | "The actor is not known or its proof is not valid.": no actor has the `client_id`, the request carries no proof or another one than the actor's, or the proof fails its checks. |
| `400` | `invalid_grant` | "The subject token is not accepted for this actor.": the subject token is over `MaxSubjectTokenBytes`, fails the [provider's rules](#subject-tokens), was not issued to the actor or to one of its clients, names a client id that is not 1 to 256 printable ASCII characters, carries `act`, expires within 5 seconds, or reached the replay limit. "The client app the person signed in with is blocked for this deployment. Use another app, sform or the admin UI.": the subject token's client is in `DeniedClientIds`. "No Storyteller account exists for this sign-in. Register once with sform or the admin UI.": the person has no account. |
| `400` | `unsupported_grant_type` | "The exchange of user tokens is not enabled.", while `Auth:TokenExchange:Enabled` is `false`; "Only the token exchange grant type is supported.", for another `grant_type`. |
| `400` | `invalid_target` | "The audience or resource is not this API.": an `audience` or `resource` other than `MachineAuth:Federation:Audience`. |
| `400` | `invalid_scope` | "The parameter scope is malformed.", checked before the actor; "The requested scope is not granted to the actor; it must include User.Impersonation.", when the granted scope would lack it. |
| `503` | `temporarily_unavailable` | "The keys to verify the request could not be retrieved.": the keys of the actor's issuer or of the identity provider cannot be fetched, or the actor's token names a `kid` its issuer has not published. "The signing key of Storyteller tokens is not available.": no signing key can be loaded or created. With `Retry-After: 5`. |

```bash
API=https://api.example.com/api

STORYTELLER_TOKEN=$(curl -sf "$API/v1/access/token" \
  -d grant_type=urn:ietf:params:oauth:grant-type:token-exchange \
  -d client_id=mcp \
  -d subject_token_type=urn:ietf:params:oauth:token-type:access_token \
  --data-urlencode "subject_token=$PERSON_TOKEN" \
  -d actor_token_type=urn:ietf:params:oauth:token-type:jwt \
  --data-urlencode "actor_token=$WORKLOAD_TOKEN" | jq -r .access_token)

curl "$API/v1/access/account" -H "Authorization: Bearer $STORYTELLER_TOKEN"
```

The generated SDK clients post the same form with `ExchangeUserTokenAsync` (C#) and `exchangeUserToken` (TypeScript); call them without a bearer token.

**Limits.**

- The body is at most 64 KiB, and the subject token, the actor token and the client assertion each at most `MaxSubjectTokenBytes`. At its maximum of 32 KiB, two tokens of that size no longer fit the body.
- An issued token lives at most `TokenLifetimeMinutes` and never past the subject token's `exp`. There is no refresh token: the actor exchanges again with a fresh subject token.
- The replay limit counts per actor and subject token (its `jti`, the `uti` of Entra ID, else a SHA-256 hash of the token), in a fixed one-minute window that starts with the first exchange, in memory per instance. Each instance records up to 50,000 subject tokens; while the record is full, every new subject token is refused with `invalid_grant`.

### Subject tokens

The subject token is a user token of the deployment's provider, checked by the provider's module with its own keys:

| Provider | Issuer and keys | Rules |
| --- | --- | --- |
| `EntraId` | The v2 (`https://login.microsoftonline.com/{tid}/v2.0`) or v1 (`https://sts.windows.net/{tid}/`) issuer of the token's `tid`, for a tenant `Auth:TenantId` admits (see below), with the keys of the API's validator and one retry after a refresh for an unknown `kid`. | RS256. The clock skew is 5 minutes, as on API routes. A delegated token: a non-blank `scp` and no `idtyp` `app`. A GUID `tid` and `oid`. The client (`azp`, else `appid`) is compared ignoring case. |
| `AuthKit` | `Auth:AuthKit:Issuer` with the API's key set, or an `Auth:TokenExchange:AdditionalIssuers` entry with the keys of its `JwksUri`; only a trailing `/` of the issuer may differ. | RS256, with a 30-second clock skew. `sub` is a WorkOS user ID (`user_…`). The client (`azp`, else `client_id`) is compared exactly. |
| `Keycloak` | The realm `Auth:Keycloak:Issuer`, with its keys. | RS256, with a 30-second clock skew. A person's access token, as on [API routes](#how-keycloak-tokens-are-checked). The client is `azp`, compared exactly, and checked against the actor's `AllowedClientIds`, not `Auth:Keycloak:AllowedClientIds`: the person signed in to the actor. |

Under Entra ID, `Auth:TenantId` decides which tenant a subject token may come from:

- A GUID pins that tenant.
- `common` accepts the token's own tenant. `organizations` does too, but refuses personal Microsoft accounts (the tenant `9188040d-6c67-4c5b-b112-36a304b66dad`).
- Another name, such as a verified domain, is pinned to the tenant of its metadata issuer (`https://login.microsoftonline.com/{tenant GUID}/v2.0`). When that issuer names no tenant, every token is refused.

For every provider, `aud` must be one of the actor's `SubjectAudiences`, `exp` is required, the token must not carry `act` (chained delegation is not exchanged; under AuthKit a top-level `act` of any value counts, even `[]`, as on [API routes](#how-authkit-tokens-are-checked)), and its client must be one of the actor's `AllowedClientIds` when the list names any. A client id, when the token names one, must be 1 to 256 printable ASCII characters (`!` to `~`, U+0021 to U+007E), which every real id is: Entra ID GUIDs, AuthKit `client_…` ids and HTTPS URLs, and Keycloak names. Another value is refused, not cut or cleaned, so a stamp, a log line or the admin UI never shows an id that looks like another. AuthKit and Keycloak ask for a refresh of their keys on an unknown `kid` and refuse that token, as on API routes. When the provider's keys cannot be fetched, the exchange answers `503`.

### Storyteller user tokens

An issued user token is an [RFC 9068](https://www.rfc-editor.org/rfc/rfc9068) access token signed with the key of the [machine tokens](#storyteller-tokens):

| Part | Value |
| --- | --- |
| Header | `alg` `RS256`, `kid` of the signing key, `typ` `at+jwt`. |
| `iss` | `MachineAuth:Federation:Issuer`. |
| `aud` | `MachineAuth:Federation:Audience`. |
| `sub` | The person's [account id](#account-ids). |
| `token_use` | `user`. Machine tokens have no `token_use`. |
| `scope` | The granted scopes, separated by spaces, always with `User.Impersonation`. |
| `act` | `{ "sub": "<actor id>" }` ([RFC 8693 §4.1](https://www.rfc-editor.org/rfc/rfc8693#section-4.1)): delegation, not impersonation. Never nested. |
| `client_id` | The actor id: the party that requested the token ([RFC 9068](https://www.rfc-editor.org/rfc/rfc9068), [RFC 8693 §4.3](https://www.rfc-editor.org/rfc/rfc8693#section-4.3)). |
| `subject_client_id` | The client app the subject token was issued to (its `azp`, `appid` or `client_id`), 1 to 256 printable ASCII characters; left out when the subject token names none. A private top-level claim, not a nested `act`, which RFC 8693 makes informational only: the [client lists](#client-apps-of-the-exchange) are access control. |
| `restrictions` | The [restrictions](#restrictions-of-actors) of the actor and, for a client app outside its `TrustedClientIds`, its `UntrustedClientRestrictions`: an array of strings, empty when there are none. |
| `auth_time` | When the person signed in, when the subject token says so. The API reads it on its routes for the [step-up](#recent-sign-in-step-up). |
| `iat`, `nbf`, `exp` | The time of the exchange, and at most `TokenLifetimeMinutes` (10) later, never after the subject token's `exp`. |
| `jti` | A GUID. |

The token carries no name or email: the API reads them from the account.

**On API routes.** `BearerAuthenticationMiddleware` hands a token of `MachineAuth:Federation:Issuer` to the Storyteller validator alone, in every build, `DEV_AUTH` included. Besides the checks of every [Storyteller token](#storyteller-tokens), a user token needs:

- a payload without two claims of one name;
- `token_use` `user`, a string `sub` and `scope`, and no `organization`, `project` or `annotation_key`;
- `act`, one object with a string `sub` and no nested `act`;
- `Auth:TokenExchange:Enabled` on, and `act.sub` the `Id` of an actor of `Auth:TokenExchange:Actors`, compared exactly;
- `subject_client_id`, when present, a string of 1 to 256 printable ASCII characters ("its subject_client_id is not a client id" otherwise), and not a client of `Auth:TokenExchange:DeniedClientIds` now; a token without it names no client;
- `restrictions`, an array of known restrictions. An unknown one refuses the token, because the API cannot enforce it.

The restrictions enforced are those of the token together with those the actor gives the token's client app now (see [Client apps of the exchange](#client-apps-of-the-exchange)). The middleware then reads the account once per call (a point read) and takes `name` and `preferred_username` from its `Name` and `UserName`; when the account no longer exists, the call gets `401`. The result is a user, not a machine: `sub` is the account id, and each scope of the token that the actor's `Scopes` still hold becomes an `scp` claim; the others are dropped. A non-negative integer `auth_time` becomes the claim `auth_time`, so the [step-up](#recent-sign-in-step-up) judges the person's sign-in as for a provider token; a token without it, or with another value, has no sign-in time and never counts as recent. The actor, the client app and the restrictions are kept for the request from the validated token (the delegation), never from claims. From there it is a user token like any other: it needs `User.Impersonation`, the role decides, and the routes for users only accept it. The [audit actor](audit-stamps.md#the-actor) is the account, with `Via` set to the actor id and `ViaClient` to the client app.

**Tokens issued to an actor.** A provider token whose `aud` is one of an actor's `SubjectAudiences` was issued to the actor, for the exchange only. As a bearer token on API routes it gets `401`, in every build and whether the exchange is on or not, even when its provider accepts it. A token of an `AdditionalIssuers` entry never passes on API routes either.

**Invitations.** Through an actor the person's email is never verified: `preferred_username` comes from the stored account, not from the provider. So `GET v1/access/invitations/mine` returns an empty list, and accepting or declining an invitation is refused with `403` (`EmailMismatch` or `EmailNotVerified`). People answer invitations with the provider's own sign-in.

**Revocation.** Every call reads the account and checks the actor and the client app, so these changes reach tokens already issued:

| Change | Takes effect |
| --- | --- |
| Deleting the account | At once: every call reads the account. |
| Removing the actor from `Auth:TokenExchange:Actors`, or turning `Enabled` off | Its tokens get `401` once the API runs with the new settings: every call checks the actor. |
| Adding a restriction to the actor, or turning `AllowSecrets` off | Once the API runs with the new settings: every call enforces the token's restrictions and those the actor has now. Removing a restriction or setting `AllowSecrets` reaches only tokens issued after. |
| Replacing `ReadOnly` by `ReadOnlyWithoutConsent` | Only for tokens issued after. A token issued under `ReadOnly` stays read-only until it expires, whatever the person allows. |
| Replacing `ReadOnlyWithoutConsent` by `ReadOnly` | Once the API runs with the new settings: no write consent has an effect any more. |
| Revoking a [write consent](access.md#write-consents) (the person) | With the next write, on another instance of the API normally a moment later: every write reads the consent, without a cache. |
| Removing a scope from the actor's `Scopes` | Once the API runs with the new settings: every call keeps only the token's scopes that the actor has now. Without `User.Impersonation` the token no longer acts for the person, and the routes answer `401`. Adding a scope reaches only tokens issued after. |
| Adding a client app to `Auth:TokenExchange:DeniedClientIds` (one client) | Its tokens get `401` once the API runs with the new settings, through every actor, and its exchanges `invalid_grant`. The cut for an app with a stable id; a dynamically registered app registers again under a new id. A token that names no client (and one issued before `subject_client_id`) is denied too while the list has an entry: it cannot show that it is not a denied one. |
| Listing client apps in the actor's `AllowedClientIds` (every unlisted client) | The exchanges of every other app, and of a token without a client, are refused once the API runs with the new settings. Their tokens stay valid until they expire, at most `TokenLifetimeMinutes`: `AllowedClientIds` is checked at the exchange only. For an immediate cut of an app with a stable id, deny it too. |
| Removing a client app from the actor's `TrustedClientIds`, or adding to its `UntrustedClientRestrictions` | Once the API runs with the new settings: the app's tokens get the untrusted restrictions. A token that names no client, such as one issued before the API recorded the client, counts as untrusted. Trusting an app, or removing an untrusted restriction, reaches only tokens issued after. |

"Once the API runs with the new settings" means after a restart: the settings are read at start, and on Azure a change of the app settings restarts the Function App, within minutes. Otherwise an issued token stays valid until it expires (`TokenLifetimeMinutes` at most, plus `ClockSkewSeconds`). There is no revocation list.

### Restrictions of actors

An actor's restrictions narrow what a person may do through it, whatever the person's role, in every build, `DEV_AUTH` included. The list is closed and holds three values, `NoSecretReveal`, `ReadOnly` and `ReadOnlyWithoutConsent`: a setting or a token that names another is refused. A token gets the restrictions of its actor and, for a client app the actor does not trust, the actor's `UntrustedClientRestrictions` (see [Client apps of the exchange](#client-apps-of-the-exchange)).

**`NoSecretReveal`** is the default of every actor; `AllowSecrets: true` removes it. A secret read through an assistant enters the model's context, the client's transcript and the model provider's logs, and prompt injection in content the model reads can ask for one. The API refusal holds whatever the model is persuaded to do.

| Operation through the actor | Answer under `NoSecretReveal` |
| --- | --- |
| A reveal (`reveal=true`) of a key/value or of one of its versions, also of a public pair | `403 ActorRestricted`, before the pair is read |
| A diff of secret versions | `403 ActorRestricted`; diffs of public values work |
| An export of key/values with secrets | `403 ActorRestricted` |
| A resolved configuration | Evaluated without secrets, with the header `X-2S-Secrets-Withheld: actor-restricted` on the `200` and the `304`, and an ETag of its own |
| Creating or resetting a machine with a `Secrets.*` scope, and replacing its federation rules | `403 ActorRestricted`: its credentials would read secrets |
| Replacing an existing [trusted issuer](#trusted-issuers) | `403 ActorRestricted`: new keys or pins would redirect the tokens of its machines. Creating a new issuer and deleting one are allowed. |
| Giving the secrets of the project to more kinds of machines: the key/value policy (see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)), or enabling a credential kind when the project has a machine of that kind with a `Secrets.*` scope that would then get them | `403 ActorRestricted`, with "The token acts for the person through an actor that may not give the secrets of the project to more machines. The person can make this change themselves.". Limiting the secrets and turning off a kind are allowed. |
| Granting `ContributorWithSecrets`, `Administrator` or `Owner`: a grant, a member's role change or an invitation | `403 ActorRestricted`, before the service checks the caller's role: the role reads secrets, and the person who gets it may be the one acting through the assistant. `Reader` and `Contributor` are allowed. |
| Writes of secrets (set, protect, import, delete) and deleting a machine | Allowed: they return no value. A write by a [write consent](access.md#what-a-write-consent-allows) never covers them |
| A delete, restore or purge of an organization, a project or a view | `403 ActorRestricted` for every actor, whatever its restrictions (see below) |

Unless the table names another message, the refusal of `NoSecretReveal` is `403` with `ErrorCode` `ActorRestricted` and "The token acts for the person through an actor that may not reveal secrets.". It comes after the role check, so a person without the role the operation needs (`ContributorWithSecrets` for a secret read) gets `403 AccessDenied`, as without the actor; only a grant of a role that reads secrets is refused before the role check. Debug builds give every user the role, so they answer `ActorRestricted` there. The restriction leaves the rest of the person's rights alone: an Administrator acting through the actor still grants `Reader` and `Contributor`, invites people with those roles, revokes roles and deletes machines. See [Secret delivery](key-values.md#secret-delivery) for secret reads in general. For reads the restriction comes before the [step-up](#recent-sign-in-step-up), as a new sign-in does not lift it; the writes and grants the restriction allows still need a recent sign-in of the person.

**`ReadOnly`** takes every change away: the token may only read. An actor names it in `Restrictions`, for all its tokens, or in `UntrustedClientRestrictions`, for the client apps it does not trust; production gives it to every MCP client app that is not trusted.

- **The rule.** `ActorRestrictionMiddleware` enforces it, after the authentication and inside `ExceptionHandlingMiddleware` (see [the order of the middlewares](#functions-open-to-machines)). For a request whose delegation carries `ReadOnly`, it lets `GET`, `HEAD` and `OPTIONS` pass, and the two operations that only read although they are a `POST` (`ReadOnlyOperations.All`): `FindDeletedAnnotations` (`POST v1/{organization}/{project}/{view}/annotations/deleted/lookup`) and `ExportKeyValues` (`POST v1/{organization}/{project}/{view}/key-values/export`). It refuses every other request. Machines, users who call directly, anonymous endpoints and timers pass unchanged.
- **The refusal** is `403` with `ErrorCode` `ActorReadOnly` and "The token acts for the person through a client app that may only read; the change is refused.". Before it throws, the middleware logs a warning with the actor, the client app, the function, the method, the error code and the restriction: a refused write leaves no audit record, so this line is its trace.
- **Before the role checks.** Unlike `NoSecretReveal`, the refusal comes before the role checks and the [step-up](#recent-sign-in-step-up): a method rule refuses uniformly and tells nothing about roles, and no new sign-in or role lifts it, so a `401` for a step-up would mislead. It also covers the writes that need no role (registering an account, a new organization, joining the [exhibition](access.md#exhibition), leaving a project) and those whose role only the service checks, and it holds in `DEV_AUTH` builds, which skip the role checks of users.
- **What it refuses besides.** View exports, dry runs of imports and the verification of a customer key (BYOK): they create a job or record state. Every HTTP trigger declares its methods and no middleware overrides them, and the function name comes from the host, so neither can be spoofed.
- **Reads keep their side effects:** the audit of reveals and binding reads, and the usage metering. `ReadOnly` says nothing about secrets, as a reveal and a resolved read are `GET`s; `NoSecretReveal` governs them. So the production default for untrusted client apps names both.
- **New routes are refused by default.** A test walks every HTTP function (`FunctionTransactionNames.All`): each one that accepts a method other than `GET`, `HEAD` or `OPTIONS` must be refused under `ReadOnly`, unless it is in `ReadOnlyOperations.All`, which lists only functions that exist and only read. The OpenAPI document adds "Through an actor, a client app that may only read gets 403 with ErrorCode ActorReadOnly, or WriteConsentNotEnough where the person can allow it other changes." to the `403` of every user operation that is not a `GET` and not in that list. An operation that a write consent covers gets a sentence that names `WriteConsentRequired` too.

**`ReadOnlyWithoutConsent`** takes the same changes away, and gives the content of one project back when the person allows it. An operator names it in `UntrustedClientRestrictions` in place of `ReadOnly`. [Write consents](access.md#write-consents) describes the consent: how a person gives it, what it covers and when it ends.

- **The rule.** The same middleware lets the same reads pass. For a change that a consent can cover, it reads the consent of the person for this client app in the project of the route. With a consent the request goes on to the role checks and the [step-up](#recent-sign-in-step-up), as a direct call does. A request that only passed by a consent keeps more limits: no secret pair, no new binding except `@public(key)`, no new reference to a secret, and no re-creation of a deleted annotation ([What a write consent allows](access.md#what-a-write-consent-allows)).
- **The refusals** are `403` too, and the middleware logs its own with the same line. `WriteConsentRequired` means that the app can ask for a consent, and `WriteConsentNotEnough` that no consent covers the change. A token that names no client app gets `ActorReadOnly`, because a consent is for one app.
- **`ReadOnly` wins.** The restrictions of the token and those the actor gives the client app now count together. When they name both, no consent has an effect. So a token issued under `ReadOnly` stays read-only until it expires, also after the operator replaced the value.
- **Three checks at the start.** The API does not start when an actor names the value and one of these is missing, also while the exchange is off:
  - `NoSecretReveal` applies too. Nobody vetted an app that a person lets write, so it never reads secrets as well. Only `AllowSecrets` takes the default away; then `UntrustedClientRestrictions` must name `NoSecretReveal`, and the value is refused in `Restrictions`.
  - `Auth:Provider` is `AuthKit`. A person gives a consent in the admin UI, which signs in with AuthKit only.
  - Outside `Development`, `Auth:AuthKit:AuthKitDomain` is one of `Auth:TokenExchange:AdditionalIssuers`. This domain signs the tokens of the client apps. When the API takes its bearer tokens from the same issuer, an app's token could pass as a direct call, and the app could approve its own consent. An additional issuer is accepted for the exchange only. So the value does not go with an AuthKit domain that is also `Auth:AuthKit:Issuer`.
- **New routes are refused by default.** `WriteConsentOperations.All` lists the functions a consent covers. A route that is not in it, a new one included, answers `WriteConsentNotEnough`, and a test walks every HTTP function to hold this.

**The lifecycle of organizations, projects and views is refused to every actor.** A delete, restore or purge ([Deletion](access.md#deletion)) answers `403 ActorRestricted` ("The token acts for the person through an actor (a client app such as an AI assistant); deleting, restoring and purging an organization, a project or a view needs the person's own sign-in.") to any token with an actor, with or without restrictions, in every build: an assistant never removes a whole target, however it is persuaded to. The handlers refuse it right after the user check (`EnsureNoActor`), before the role. Under `ReadOnly` the middleware refuses these six operations first, and answers `ActorRestricted` for them instead of `ActorReadOnly` (`ActorRefusedOperations`), so the code is the same for every actor; the OpenAPI document names `ActorRestricted` in their `403`. The reads of a deletion stay open to actors.

**Deciding about a write consent is refused to every actor too.** Looking a code up, allowing it and revoking a consent are in the same list (`ActorRefusedOperations`), and answer `403 ActorRestricted` with "The token acts for the person through an actor (a client app such as an AI assistant); only the person decides what a client app may write, in the admin UI.". The list of the consents is a `GET`, which the middleware lets pass, so its handler refuses every actor.

### Client apps of the exchange

The subject token names the client app the person signed in to the actor with: its `azp`, else `appid`, else `client_id` (`UserSubjectTokenRules.GetClientId`). Under AuthKit a dynamically registered client (DCR) has an id like `client_01…`, new for each registration, and a client of a client ID metadata document (CIMD) is expected to have the HTTPS URL of its document; under Entra ID the id is the app's client id, a GUID, and under Keycloak the client's name. The exchange checks it (1 to 256 printable ASCII characters, see [Subject tokens](#subject-tokens)), writes it into the token as `subject_client_id`, and every call through the token applies the client lists to it.

**The lists** are arrays, never dictionaries keyed by client id: a CIMD id contains `:`, which is the path separator of the configuration.

| Setting | Scope | Compared | Meaning |
| --- | --- | --- | --- |
| `AllowedClientIds:*` | the actor | per provider: ignoring case under Entra ID, exactly under AuthKit and Keycloak | The hard gate: with entries, every other client app is refused at the exchange, and so is a token that names no client. |
| `Auth:TokenExchange:DeniedClientIds:*` | every actor | trimmed, ignoring case | Client apps refused even when an actor allows or trusts them. |
| `TrustedClientIds:*` | the actor | trimmed, exactly | Client apps that act with the actor's own restrictions only. |
| `UntrustedClientRestrictions:*` | the actor | | Restrictions added for every client app outside `TrustedClientIds`, a token without a client included. |

They combine in this order:

1. `AllowedClientIds`, when it has entries, refuses every app it does not list. Listing only the trusted apps there refuses every dynamically registered one: that is the switch for a hostile DCR client.
2. A client app of `DeniedClientIds` is refused.
3. A client app of `TrustedClientIds` gets the actor's own restrictions: `NoSecretReveal` unless `AllowSecrets`, and its `Restrictions`.
4. Every other client app gets them plus `UntrustedClientRestrictions`.

A [write consent](access.md#write-consents) of a person sits below these lists. An app of the fourth step uses one when `UntrustedClientRestrictions` names `ReadOnlyWithoutConsent`. A trusted app needs none, unless the actor's own `Restrictions` name the value, and gets `409 Conflict` when it asks for one. An app that is denied, or not allowed, gets no token, so a consent does nothing for it.

Trust never removes a restriction of the actor itself. A wider match is safe only for refusing, so the deny list ignores case and the trust list does not: Keycloak's dynamic registration lets a registrant pick a case variant of a trusted id, and URL paths are case-sensitive. Entra ID tokens carry lower-case GUIDs, so write Entra ID apps in lower case in `TrustedClientIds`. `DeniedClientIds` holds for the whole exchange, so an emergency entry never makes two actors that share a subject audience differ in policy.

**At the exchange** a client app of `DeniedClientIds` is refused with `invalid_grant` and "The client app the person signed in with is blocked for this deployment. Use another app, sform or the admin UI.", before the account is read, and the API logs at `Information` "A user token exchange by the actor {ActorId} is refused: the client {ClientId} is in Auth:TokenExchange:DeniedClientIds". The issued token carries the restrictions the client gets, and the answer lists them, so the actor knows them: the MCP server hides its write tools under `ReadOnly`, and under `ReadOnlyWithoutConsent` it can ask for a [write consent](mcp.md#write-consent).

**On API routes** every call applies the current lists to the token's client: a client app of `DeniedClientIds` gets `401`, like a token of a removed actor, and the log names the client; the restrictions enforced are the token's and those the actor gives the client now. A token without `subject_client_id`, such as one exchanged by an older API, counts as untrusted. `AllowedClientIds` is checked at the exchange only, so an app removed from it keeps its live tokens until they expire. See **Revocation** in [Storyteller user tokens](#storyteller-user-tokens).

**Attribution.** The client app reaches the [audit actor](audit-stamps.md#the-actor) as `ViaClient`, next to `Via`: every stamp, the annotation audit, the key/value audit with its `BindingRead` counts (per client app), the [access audit](access-audit.md) and the view exports. The manifests of resolved reads are kept per client app too, so one app's manifest never answers another app's read, and every app's binding reads are audited ([The dependency manifest](inheritance.md#the-dependency-manifest)).

**Logs.** For a request through an actor, `BearerAuthenticationMiddleware` opens a logging scope `{ DelegatedActor: <actor id>, DelegatedClient: <client id or "(none)"> }` around the rest of the request, so the handlers' logs carry both (Application Insights shows scopes as custom dimensions). After the request it writes one `Information` line, for reads too, so every request of a client app is in the logs (under load they are [sampled](telemetry.md), so a missing line proves nothing): "A request {FunctionName} {Method} of the account {AccountId} via {ActorId} (client {ClientId}) answered {StatusCode}". A request that throws gets no such line: `ExceptionHandlingMiddleware`, which sits outside the bearer middleware, logs its refusal or error and opens the same scope for it. The exchange names the client, cut to 64 characters, in every line it writes after the subject token is accepted, such as the missing account, the replay limit, the dropped scopes and the issued token; a client id it refuses as not recordable is not logged.

**The start notice.** While the exchange is on, `TokenExchangeActorNotice` logs once at start:

| Level | When | Text |
| --- | --- | --- |
| Warning | An actor has no `AllowedClientIds`, and no `UntrustedClientRestrictions` that add to its own restrictions (`NoSecretReveal` alone adds nothing without `AllowSecrets`) | "The actor {ActorId} of Auth:TokenExchange:Actors has no AllowedClientIds: a token any client got for its SubjectAudiences ({SubjectAudiences}) is accepted for the exchange. List the clients to narrow it, or set UntrustedClientRestrictions (for example ReadOnly and NoSecretReveal) for the clients outside TrustedClientIds." |
| Information | An actor has no `AllowedClientIds`, and `UntrustedClientRestrictions` that add to its own restrictions | "The actor {ActorId} of Auth:TokenExchange:Actors accepts a token of any client for {SubjectAudiences}; the clients outside its {TrustedCount} TrustedClientIds get {UntrustedClientRestrictions}." |
| Warning | An actor with `AllowSecrets` has no `AllowedClientIds`, and its `UntrustedClientRestrictions` lack `NoSecretReveal` | Names the actor and ends "every client may read the person's secrets through it; add NoSecretReveal to UntrustedClientRestrictions." |
| Warning | An untrusted client app of an actor gets both `ReadOnly` and `ReadOnlyWithoutConsent` | "The actor {ActorId} of Auth:TokenExchange:Actors names ReadOnly and ReadOnlyWithoutConsent: ReadOnly wins, so no write consent of a person has an effect." |
| Warning | An actor has `TrustedClientIds`, but no `UntrustedClientRestrictions` that add to its own restrictions | Names the actor and ends "TrustedClientIds has no effect without UntrustedClientRestrictions that add to the actor's own restrictions." |
| Warning | An id of `DeniedClientIds` is also in an actor's `TrustedClientIds` or `AllowedClientIds` | Names the id and the actor and ends "it is denied." |
| Warning | An actor with `AllowedClientIds` trusts a client that list does not name | Names the id and the actor and ends "the exchange refuses it, so its trust never applies." |
| Information | `DeniedClientIds` has entries | The number of denied clients; the ids are in the settings. |

Overlaps and lists without effect are warnings, not failures: a failed start takes down the whole API, the admin UI and `sform` with it, and the deny list must work in a hurry.

**Limits.**

- A dynamically registered app is attributed per registration, not per app, and cannot be trusted by id: its id is new with every registration, and anyone can register a client with the same name. A denied one registers again under a new id; `AllowedClientIds`, or turning dynamic registration off at the identity provider, holds against it. A write consent is for one client id, so an app that registers again needs a new one.
- Never trust a CIMD client whose document lists only loopback redirects: any local process can present its URL. A person may still let such an app write in one project by a [write consent](access.md#limits-of-the-write-consents).
- Every change of the lists needs the API to restart with the new settings, which takes minutes. A deny list without a restart is not offered.

### Configuration of the exchange

The settings live under `Auth:TokenExchange` and are validated at startup, also while the exchange is off, so turning it on cannot surface old mistakes:

| Key | Default | Notes |
| --- | --- | --- |
| `Enabled` | `false` | Off: `POST v1/access/token` answers `unsupported_grant_type`, and Storyteller user tokens get `401`. On: at least one actor is required. |
| `Actors:*` | none | The actors, see below. |
| `DeniedClientIds:*` | none | [Client apps](#client-apps-of-the-exchange) (`azp`, `appid` or `client_id` of the subject token) refused for every actor: their exchanges with `invalid_grant`, their live tokens with `401`. Compared trimmed and ignoring case. The kill switch for apps with stable ids (CIMD URLs, Entra ID apps, Keycloak clients), not for dynamically registered ones, which register again under a new id; the actor's `AllowedClientIds` cuts those off. No blank entries. |
| `AdditionalIssuers:*:Issuer`, `AdditionalIssuers:*:JwksUri` | none | AuthKit only: further issuers of the deployment's WorkOS environment whose user tokens may be exchanged, such as the AuthKit domain that issues the tokens MCP clients sign in with, each with the HTTPS URL of its key set. Accepted for the exchange only, never as bearer tokens on API routes. Refused under Entra ID and Keycloak, when equal to `Auth:AuthKit:Issuer` (its tokens already pass on API routes), and when listed twice. |
| `TokenLifetimeMinutes` | `10` | The longest lifetime of an issued token, 5 to 15. Never longer than the subject token's `exp`. |
| `MaxExchangesPerSubjectTokenPerMinute` | `10` | The replay limit: exchanges of one subject token by one actor per minute and instance, 1 to 60. |
| `MaxActorTokenAgeMinutes` | `1500` | The longest time since the `iat` of a [workload identity](#actors-and-their-proof) `actor_token`, 5 to 1,500 (25 hours). An older token, or one without `iat`, is refused, whatever its `exp`. The default covers the whole life of a managed identity token, 1,445 minutes from its `iat`: a value below 1,445, such as the former 1,440, refuses the MCP server's token in its last minutes, while the identity endpoint may still hand it out. |

An actor, `Auth:TokenExchange:Actors:{n}`:

| Key | Required | Default | Notes |
| --- | --- | --- | --- |
| `Id` | yes | | The `client_id` of its exchanges, and the `act.sub` and `client_id` of its tokens. At most 64 letters, digits, `-`, `.`, `_` or `~`, and unique ignoring case. It reaches audit stamps as `Via`. |
| `Authentication:WorkloadIdentity:Issuer`, `:Subject`, `:Audience`, `:JwksUri` | one proof | | A [workload identity](#actors-and-their-proof). `Issuer`, `Subject` and `Audience` are required; `Issuer` and `JwksUri` (optional) are HTTPS URLs. |
| `Authentication:ClientAssertion:JwksUri` | one proof | | A [client assertion](#actors-and-their-proof). An HTTPS URL; needs `MachineAuth:Federation:PublicBaseUrl`. |
| `Authentication:ClientSecretHash` | one proof | | A [client secret](#actors-and-their-proof): the hex SHA-256 hash of the secret, 64 digits. `Development` only. |
| `SubjectAudiences:*` | yes | | The audiences of the tokens issued to the actor: the subject token's `aud` must be one of them. At least one and none blank. None may be the API's own audience (`api://{Auth:ClientId}`, `{Auth:ClientId}`, any of `Auth:AuthKit:Audiences`, `Auth:AuthKit:Audience` even while `Audiences` overrides it, or `Auth:Keycloak:Audience`, compared ignoring case and a trailing `/`): a token issued for the API would become exchangeable, and the API would refuse its own users' tokens. |
| `AllowedClientIds:*` | no | none | The clients the subject token may be issued to (`azp`, `appid` or `client_id`), the hard gate: with entries, every other client app is refused, and so is a token that names none. Empty: any client; with no `UntrustedClientRestrictions` either, the API logs a warning at start while the exchange is on (see **The start notice** in [Client apps of the exchange](#client-apps-of-the-exchange)). No blank entries. |
| `TrustedClientIds:*` | no | none | Client apps that act with the actor's own restrictions only. Compared trimmed and exactly; write Entra ID apps in lower case. No effect without `UntrustedClientRestrictions`. No blank entries. |
| `UntrustedClientRestrictions:*` | no | none | [Restrictions](#restrictions-of-actors) added for every client app outside `TrustedClientIds`, a token without a client included. Known values only: `NoSecretReveal`, `ReadOnly`, `ReadOnlyWithoutConsent`. `ReadOnlyWithoutConsent` in place of `ReadOnly` turns the [write consents](access.md#write-consents) on. It has three checks at the start (see [Restrictions of actors](#restrictions-of-actors)). |
| `Scopes:*` | no | `User.Impersonation` | The most an issued token carries. Storyteller scopes only, and it must contain `User.Impersonation`. |
| `Restrictions:*` | no | none | [Restrictions](#restrictions-of-actors) on top of the default, for every client app, a trusted one included. Known values only: `NoSecretReveal`, `ReadOnly`, `ReadOnlyWithoutConsent`, the last with the same checks as above. |
| `AllowSecrets` | no | `false` | `true` removes `NoSecretReveal` from the defaults. Refused together with `NoSecretReveal` in `Restrictions`. It does not remove `NoSecretReveal` of `UntrustedClientRestrictions`, so with both an untrusted client app still reads no secret. |

Exactly one proof must be set. Actors may share a `SubjectAudiences` entry, one per workload identity of a resource, only with the same policy: the same restrictions and scopes (as `Restrictions`, `AllowSecrets` and `Scopes` give them), and the same `AllowedClientIds`, `TrustedClientIds` and `UntrustedClientRestrictions`, compared as sets of trimmed entries; otherwise a token issued for the restricted actor could be exchanged by the other. `DeniedClientIds` holds for the whole exchange, so it is no part of a policy. The replay limit counts per actor.

```jsonc
"Auth": {
  "TokenExchange": {
    "Enabled": true,
    "DeniedClientIds": [ "https://blocked.example.com/client.json" ],  // refused for every actor
    "Actors": [
      {
        "Id": "mcp",
        "Authentication": {
          // the MCP server's managed identity, with v1 tokens for the app registration api://storyteller-token-exchange
          "WorkloadIdentity": {
            "Issuer": "https://sts.windows.net/{tid}/",
            "Subject": "{object id of the managed identity}",
            "Audience": "api://storyteller-token-exchange"
          }
        },
        "SubjectAudiences": [ "https://mcp.example.com/mcp" ],  // the values the MCP server logs at start
        "AllowSecrets": false,                                   // NoSecretReveal
        "TrustedClientIds": [ "https://client.example.com/oauth/client-metadata.json" ],  // its own restrictions only
        // every other client app; with "ReadOnlyWithoutConsent" in place of "ReadOnly" a person can allow it to write
        "UntrustedClientRestrictions": [ "ReadOnly", "NoSecretReveal" ]
      }
    ]
  }
}
```

In `local.settings.json` and the app settings, the keys are flat, for example `Auth:TokenExchange:Actors:0:SubjectAudiences:0` (`Auth__TokenExchange__Actors__0__SubjectAudiences__0`) and `Auth:TokenExchange:DeniedClientIds:0` (`Auth__TokenExchange__DeniedClientIds__0`).

### Discovery of the issuer

Two anonymous routes under the API base describe the Storyteller issuer, for the actors and anyone who verifies Storyteller tokens:

| Route | Content | `Cache-Control` |
| --- | --- | --- |
| `GET /api/.well-known/oauth-authorization-server` | [RFC 8414](https://www.rfc-editor.org/rfc/rfc8414) metadata of the issuer | `public, max-age=300` with `MachineAuth:Federation:PublicBaseUrl`; `no-store` without it, because its URLs then come from the request's host |
| `GET /api/.well-known/jwks.json` | The JWK Set of the signing keys | `public, max-age=300`; `no-cache` while no key is stored |

```json
GET /api/.well-known/oauth-authorization-server
{ "issuer": "https://storyteller.example.com",
  "token_endpoint": "https://api.example.com/api/v1/access/token",
  "jwks_uri": "https://api.example.com/api/.well-known/jwks.json",
  "response_types_supported": [],
  "grant_types_supported": [ "urn:ietf:params:oauth:grant-type:token-exchange" ],
  "token_endpoint_auth_methods_supported": [ "private_key_jwt" ],
  "token_endpoint_auth_signing_alg_values_supported": [ "RS256", "RS384", "RS512", "PS256", "PS384", "PS512", "ES256", "ES384", "ES512" ] }

GET /api/.well-known/jwks.json
{ "keys": [ { "kty": "RSA", "kid": "…", "use": "sig", "alg": "RS256", "n": "…", "e": "AQAB" } ] }
```

- `issuer` is `MachineAuth:Federation:Issuer`. RFC 8414 clients need an `https` issuer, and the default `urn:storyteller:{MachineAuth:TrustDomain}` is not one: set an `https` URL before such clients rely on the metadata. Changing the issuer rejects the Storyteller tokens already issued, machine tokens included.
- The document is served under the API base, not at the location RFC 8414 derives from the issuer, so give clients its URL.
- `token_endpoint` and `jwks_uri` start with `PublicBaseUrl`, else with the request's scheme and host plus `/api`, never with `X-Forwarded-Host`.
- `token_endpoint_auth_methods_supported` adds `client_secret_post` in the `Development` environment only.
- The metadata is served while the exchange is off too; `v1/auth/configuration` tells whether it is on.
- The JWK Set holds the keys the API accepts: the one stored key, never a next one, because the key rotates only by the [emergency procedure](#security-notes). The route never creates a key and reads the store no more often than token validation does. While no key is stored, `keys` is empty. When the store cannot be read and no key is loaded, it answers `503` with no body, `Cache-Control: no-store` and `Retry-After: 5`.

The SDKs read both with `GetAuthorizationServerMetadataAsync` and `GetJsonWebKeySetAsync` (C#), and with `getAuthorizationServerMetadata` and `getJsonWebKeySet` (TypeScript).

### Security of the exchange

- **Audience binding.** The subject token's `aud` must be one of the actor's `SubjectAudiences`, so a token a person gave another application cannot be exchanged by this actor. The other way round, a token issued to an actor is refused as a bearer token on API routes, so the actor's tokens never reach the API as they are.
- **Actor proof.** The proof and a subject token issued to the actor are both needed. A workload identity and a client assertion keep no secret in the API's settings. Keys come only from the actor's settings, never from a URL a token names, through the same fetch as the keys of trusted issuers: no proxy, no redirect, and public addresses only unless `AllowPrivateNetworks` is set (see [Security notes](#security-notes)).
- **Short lives and replay.** An issued token lives at most 15 minutes and never past the subject token's `exp`. The replay limit bounds how often a stolen subject token is exchanged per instance and minute, and a client assertion is accepted once per instance.
- **No leaks in refusals.** A refused actor or subject token gets one fixed text; the reasons go to the logs, never with tokens. An unknown actor and a bad proof answer alike.
- **Who adds trust.** Actors and additional issuers are deployment settings, so only operators add them. Projects keep their own [trusted issuers](#trusted-issuers), for machines only, and Storyteller's own issuer cannot be one of them.
- **Restrictions** run in every build, and tightening an actor, denying a client app or taking it out of `TrustedClientIds` reaches the tokens already issued (see **Revocation** in [Storyteller user tokens](#storyteller-user-tokens)).
- **Client apps.** The client app of the subject token is recorded on every change, logged with every request, and decides the restrictions: a client app the actor does not trust gets `UntrustedClientRestrictions` (see [Client apps of the exchange](#client-apps-of-the-exchange)). The id is checked, never cut or cleaned.
- **Write consents.** Only the person decides about one: in a direct call, after a [recent sign-in](#recent-sign-in-step-up) while the step-up is on, by a code that works for their account only. An app can't approve its own consent, because every route that decides refuses an actor, and because the tokens of the client apps come from an issuer that the API's routes don't accept. The last holds outside `Development` only, and the start checks it (see [Restrictions of actors](#restrictions-of-actors)). A person who allows an app takes the risks listed in [Limits of the write consents](access.md#limits-of-the-write-consents).
- **No equality oracle under `NoSecretReveal`.** A caller who may write secrets but not read them, such as a person through the actor, never has a secret compared with the stored value: a set of the same secret writes a new version, and an import, also as a dry run, reports such an item as `Update`, never `Unchanged`. Public values keep the comparison.

## Machine authentication policy

A project enables one or more **machine credential kinds**, and each machine uses one of them. Machines of different kinds can work side by side in one project, for example an API-key service next to one with a certificate.

| Kind | The machine sends |
|---|---|
| `ApiKey` | `Authorization: ApiKey` with its structured `2s.` key. |
| `Certificate` | Its client certificate. |
| `CertificateAndApiKey` | A certificate (its own, or a shared certificate of the project) and its API key. |
| `ClientCredentials` | `Authorization: Bearer` with a token of the identity provider, see [Machine access with client credentials](#machine-access-with-client-credentials). |
| `Federated` | `Authorization: Bearer` with a short-lived Storyteller token, exchanged for a token of its own platform. It has no secret. See [Machine access with workload identity federation](#machine-access-with-workload-identity-federation). |

`sform` signs in as a machine of any of these kinds from environment variables, see [Machine sign-in for pipelines](#machine-sign-in-for-pipelines).

**Shared certificates follow `CertificateAndApiKey`.** A shared certificate is the certificate half of a `CertificateAndApiKey` login, so the policy needs no setting of its own for it:

* A project issues shared certificates (`POST …/access/certificates`) only while it enables `CertificateAndApiKey`; otherwise the call returns `400` with `ErrorCode` `MachineAccessNotSupported`. The deployment and the plan come before that, as for [a new machine](#machine-authentication-policy). Listing and revoking work under every policy, so they can be cleaned up after the kind is disabled.
* A shared certificate is accepted only together with the API key of a `CertificateAndApiKey` machine of the same project, and only while the project enables that kind. An API key whose machine kind is not recorded is refused with a shared certificate. A machine of another kind that sends a shared certificate is rejected, even if its API key alone would pass. So a shared certificate never makes an `ApiKey` machine look like one with a certificate, for example for [secret delivery](key-values.md#only-these-machines-get-secrets).
* Disabling `CertificateAndApiKey` stops every shared certificate of the project at once, without revoking them; enabling it again lets them work again.
* Issuing and revoking a shared certificate are recorded in the [access audit](access-audit.md) (`SharedCertificateIssued`, `SharedCertificateRevoked`) with its thumbprint, label and validity, never the PFX or its password. Revoking a revoked certificate changes and records nothing.

The policy (`MachineAuthenticationPolicy`) is stored on the project's access point, replaced with its ETag so a membership changed at the same moment is kept, and every change is recorded in the [access audit](access-audit.md) (`MachineAuthenticationPolicyChanged`) in the same transaction:

| Property | Description |
|---|---|
| `EnabledCredentialKinds` | The kinds the project's machines may use. |
| `CredentialKind` | The default kind: preselected for a new machine, and used when a create request names none. One of the enabled kinds. |
| `CertificateLifetimeDays` | The default certificate lifetime of new machines, in days. When it is not set, `MachineAuth:CertificateLifetimeDays` (365) applies. |
| `TurnedOffCredentialKinds` | The kinds that the project has enabled and the deployment turned off (see below). It is missing when there are none. Send it back in a `PUT` as you read it: it never enables a kind, but the project keeps the ones it has, also when the deployment offers them again since your read. |

**Kinds a deployment turns off.** A deployment can turn kinds off for every project, whatever the policies say. A kind is off when one of these says so:

* **The app settings.** `MachineAuth:DisabledCredentialKinds` lists the kinds; it is empty by default. It holds from the first request on, and a change needs a restart. A deployment whose front end passes no client certificates (such as one without mTLS yet) lists `Certificate` and `CertificateAndApiKey`, so nobody creates machines that could never sign in. The hosted platform also lists `ClientCredentials`.
* **The platform, while the API runs.** The section `Availability` of the API's own configuration turns more kinds off within one poll and without a restart, for example `ClientCredentials` when the identity provider has a problem. It never turns on what the app settings turned off, and it can't turn off `Federated` or the default kind. See [What the platform turns off](own-configuration.md#what-the-platform-turns-off).

| With a kind that is turned off | Answer |
|---|---|
| Sign in as a machine of the kind, or renew its certificate | `401`, as for any refused credential |
| Create a machine of the kind, or reset one | `409 FeatureNotOffered`: "This deployment doesn't offer machines with a certificate (Certificate)." |
| Issue a shared certificate, while `CertificateAndApiKey` is off | `409 FeatureNotOffered` |
| Enable the kind in a project that doesn't have it yet | `409 FeatureNotOffered` |
| Save the policy of a project that has the kind already | Works, and the kind stays stored |
| List, read and delete its machines; list and revoke shared certificates | Works |

* **The policy keeps the kind.** The effective policy (`GET` below, and every check of a machine call) leaves the turned-off kinds out of `EnabledCredentialKinds` and names them in `TurnedOffCredentialKinds`. A `PUT` keeps the ones that are turned off at that moment, whether its body names them or not. One that is offered again since the client read the policy is kept only when the body sends it back, in `TurnedOffCredentialKinds`. So a client that sends it back loses no kind when it saves another setting. The machines of the kind work again once it is on again. The default is not kept: when the turned-off kind was the default, `GET` names another enabled kind as `CredentialKind`, and a `PUT` stores the one of its body.
* **Nothing takes its place.** When every kind of the project is turned off, the project accepts no machine: `EnabledCredentialKinds` is empty and there is no `CredentialKind`. It doesn't fall back to `MachineAuth:DefaultCredentialKind`, which would let in machines nobody allowed, such as old API keys in a project of certificates. An Administrator enables another kind. Until then, creating a machine without naming a kind answers `400 MachineAccessNotSupported`.
* **Secrets stay closed.** A project that gives its secrets only to machines of a turned-off kind keeps that limit, so nobody else gets them (see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)). The same holds when the project turns off the kind itself.
* **The start** fails when `MachineAuth:DefaultCredentialKind` is one of the kinds in `MachineAuth:DisabledCredentialKinds`, or when the list names a kind that doesn't exist.

**Kinds a plan doesn't include.** While the deployment uses [plans](plans.md), the kinds `Federated`, `Certificate` and `CertificateAndApiKey` need a feature of the organization's plan (`FederatedMachines` and `Certificates`). `ApiKey` and `ClientCredentials` never do. Without the feature:

* creating a machine of the kind, issuing a shared certificate, and enabling the kind in a project that doesn't have it yet answer `409 FeatureNotInPlan`;
* the machines that exist go on for 60 days after the feature ended, then each of their calls answers `403 FeatureNotInPlan` (see [The 60 days](plans.md#the-60-days));
* a policy that has the kind already can still be saved, and turning the kind off always works.

For something new, such as a machine, the order of the checks is always the same: the deployment, the plan, then the policy of the project. A call of an existing machine asks the plan last, after the policy of the project.

Without a stored policy a project enables only `MachineAuth:DefaultCredentialKind` (`ApiKey`). A policy stored before projects could enable several kinds has only `CredentialKind`; it enables that one kind. `Federated` machines also need a deployment that registers [federation](#configuration) and the project's [trusted issuers](#trusted-issuers). The issuers are kept apart from the policy, so a policy `PUT` never touches them.

`GET v1/access/points/{organization}.{project}/machine-authentication` returns the policy with every property filled, so a client does not have to know the deployment defaults. The one exception: when the deployment turned off every kind of the project, `EnabledCredentialKinds` is empty and there is no `CredentialKind`. `TurnedOffCredentialKinds` then says which kinds these are. The read needs `Contributor`, because Contributors create machines. `PUT` on the same route sets it, needs `Administrator`, and returns the filled policy too. It replaces the project's access point under its ETag with only the policy changed, so the members, the description, the [settings](access.md#project-settings) and the key/value policy stay; a concurrent change of the project makes it read again and retry once, and a second failure answers `409 Conflict`. Through an actor under `NoSecretReveal`, which may not enable a kind whose machines would then get secrets (see [Restrictions of actors](#restrictions-of-actors)), a change of the policy itself, or of the machines that get secrets (`SecretDeliveryKinds`), between that check and the write answers `409 Conflict` too, and nothing is stored. The same goes for a change of the policy while anybody saves one with a kind that a plan decides about and the project has already, or with a kind that is kept because it is turned off, or was when the client read the policy. The body may leave out `CredentialKind` (the first listed kind becomes the default) and `CertificateLifetimeDays` (the project then follows the deployment default). A body with only `CredentialKind` enables that one kind, as older clients send it. `PUT` returns `400` when:

* the body is empty, `null` or not a policy;
* no kind is enabled;
* a kind does not exist, or one string names several kinds, joined by commas (`"ApiKey, Federated"`);
* `CredentialKind` is not one of `EnabledCredentialKinds`;
* `CertificateLifetimeDays` is outside `MachineAuth:MinCertificateLifetimeDays` to `MachineAuth:MaxCertificateLifetimeDays` (1 to 3,650 days).

It returns `409` when it enables a kind that the project doesn't have yet and that the deployment turned off (`FeatureNotOffered`) or that the plan of the organization doesn't include (`FeatureNotInPlan`).

```json
PUT v1/access/points/acme.billing/machine-authentication
{ "EnabledCredentialKinds": [ "ApiKey", "Certificate" ], "CredentialKind": "Certificate", "CertificateLifetimeDays": 90 }
```

The same with `sform`, which sets the whole policy (`-k` is required, the first `-k` is the default unless `-d` names another, and without `-l` the project follows the deployment default):

```
sform account machine machine-auth -k api-key -k certificate -d certificate -l 90
sform account machine machine-auth                 # prints the policy
sform account machine create -k api-key            # without -k: the project default
sform account machine create -s                    # CertificateAndApiKey with a shared certificate, no certificate of its own
sform account machine create -w -m configuration-transfer   # Annotation.Read/Write, Configuration.Read/Write and Configuration.Transfer (Administrator)
```

**Creating a machine.** `MachineAccessCreate.Scopes` lists the machine's [scopes](#scopes-of-machines) by their enum names (`AnnotationRead` to `KeyValueManage`), in any case. A number that is not a defined scope (for example `[99]`) answers `400` with "The machine scope 99 doesn't exist.". A name that is not a scope (for example `"Bogus"`, or the scope string `"Annotation.Read"`, which only `sform` accepts) is not a valid body and answers `400` with "The request body is not a machine (at $.Scopes[0]).". Each value is one scope, so names joined by commas (`"AnnotationWrite, ConfigurationRead"`) get the same `400`. Create then adds the read scope of each write scope (`AnnotationRead` for `AnnotationWrite`, `ConfigurationRead` for `ConfigurationWrite`, `SecretsRead` for `SecretsWrite`), drops duplicates and stores the list in enum order; the response carries it the same way. A list without a runtime scope (missing, empty, or management scopes only) answers `400` with "A machine needs at least one runtime scope: AnnotationRead, AnnotationWrite, ConfigurationRead, ConfigurationWrite, SecretsRead or SecretsWrite.". None of these has an `ErrorCode`. A machine with a `Secrets.*` scope needs `ContributorWithSecrets` on the project, and one with a management scope `Administrator`, or `403 AccessDenied` with "No Administrator access to 'acme.billing'."; any other machine needs `Contributor` (see [Scopes of machines](#scopes-of-machines)). `MachineAccessCreate.CredentialKind` picks the kind; without it the project default is used. A kind that the deployment turned off fails with `409` `FeatureNotOffered`, then one that the plan doesn't include with `409` `FeatureNotInPlan`, then one that the project does not enable with `400` `MachineAccessNotSupported`. `MachineAccessCreate.UseSharedCertificate` creates a `CertificateAndApiKey` machine with no certificate of its own: it gets only its API key, `UsesSharedCertificate` is set, and it signs in with one of the project's shared certificates and that key. Any other kind with `UseSharedCertificate` fails with `400` `MachineAccessNotSupported`. `MachineAccessCreate.FederationRules` is required for a `Federated` machine and fails with `400` on any other kind (see [Federation rules](#federation-rules)). A machine with a certificate of its own gets `MachineAccessCreate.CertificateLifetimeDays`, or else the project's default lifetime, clamped to the deployment's minimum and maximum. The machine keeps its kind and its lifetime: reset and delete follow the kind, and a certificate renewal issues the new certificate with the same lifetime. Machines created before the lifetime was stored renew with `MachineAuth:CertificateLifetimeDays`.

**Every machine call** is accepted only when the machine presents what its own kind requires, the deployment still offers that kind, and the project still enables it. After that, the [plan](plans.md) of the organization is asked. A `CertificateAndApiKey` machine that sends only its API key is rejected, even if the project also enables `ApiKey`. Likewise one that sends only its certificate is rejected, even if the project also enables `Certificate`: a machine certificate takes its machine's kind from the machine access document, and the certificate of a machine whose kind has none is refused. The scopes the credentials carry come from the same document as the kind, for an API key and for a certificate. A machine without scopes is refused with `401`. Each operation then checks its scopes against the machine document (see [Scopes of machines](#scopes-of-machines)). A `Federated` machine sends a Storyteller token, and each call reads the machine to check its stored kind (see [Storyteller tokens](#storyteller-tokens)). Disabling a kind stops every machine of that kind at once (up to the 60-second cache of the policy); enable it again and they work again. To move a machine to another kind, create a new machine and delete the old one.

**A machine acts only in its own project.** An API key carries the organization and project it was issued for, a certificate names them in its SAN, and a Storyteller token in its claims; `MachineAuthenticationMiddleware` and `BearerAuthenticationMiddleware` keep them for the request. Every call, the certificate renewal too, must name exactly that organization and project in its route, compared ordinally, or it gets `401` before anything of the route's project is read (`MachineCredentialScope`). Checking the credentials comes first, and reads their own records and the policy of the project they were issued for. A machine identity that names no project is refused the same way, except a client-credentials token of the identity provider, which names none: its machine is found by its id in the route's project only. The organization and project of a route are [names](access.md#names), checked before any credential (`400 InvalidName`).

## The machine certificate authority

The API signs the certificates of machines, and the shared certificates, with a certificate authority (CA) of its own, one for the whole deployment. A client certificate signs in only when it chains to it. **Whoever has the CA's private key can issue a certificate**, so `MachineAuth:Authority:Kind` decides where that key is:

| Kind | The private key | Where |
|---|---|---|
| `KeyVault` | In Azure Key Vault, which signs with it. It is an RSA key of 4,096 bits that can't be exported. The database holds only the certificate and the identifier of the key version. | Every deployment that uses certificates |
| `Cosmos` (default), `Configuration` | In the database, in a PKCS#12 without a password. Anybody who reads the database or a backup has it. | Development only |

| Setting | Default | Meaning |
|---|---|---|
| `MachineAuth:Authority:KeyVault:VaultName` | `default` | The name of the vault: its address is `AzureKeyVaults:{VaultName}`. |
| `MachineAuth:Authority:KeyVault:KeyName` | `storyteller-machine-ca` | The key in that vault. |
| `MachineAuth:Authority:IsAutoBootstrapEnabled` | `true` | Whether the API may create the CA. When it is `false` and there is none, issuing a certificate fails. |
| `MachineAuth:Authority:RefreshInterval` | `01:00:00` | How long an instance keeps the CA and the trusted certificates before it reads them again. |
| `MachineAuth:CaLifetimeYears` | `20` | The lifetime of a new CA. |

The API signs in to the vault as it does for [key/value pairs](key-values.md): in production with the managed identity of `AZURE_CLIENT_ID`, and with `KeyValues:Protection:Emulator` it uses Lowkey Vault, which production refuses. The identity needs to create a key, to sign with it and to update its properties (`Key Vault Crypto Officer` has all three).

**The checks at the start.** The API doesn't start:

* with an unknown kind, or with `KeyVault` when `AzureKeyVaults:{VaultName}` isn't an `https` address;
* outside `Development`, while `Certificate` or `CertificateAndApiKey` is on, when the kind isn't `KeyVault`, or when `KeyValues:Protection:Emulator` is `true`: the emulator lets anybody use the key;
* outside `Development`, while one of them is on, when `MachineAuth:IsCertificateHeaderFromClientAllowed` is `false`: no machine could sign in with its certificate.

Both kinds are on by default. So a deployment without client certificates turns them off with [`MachineAuth:DisabledCredentialKinds`](#machine-authentication-policy), and then it starts with any kind of CA. These checks look at the app settings only: turning the kinds off in the platform doesn't replace them, because the API reads that after its start.

**When it is created.** The first certificate that the API issues creates the CA; nothing else does. When two instances create it at the same time, both make a version of the key, but the CA has one id in the database (`cau.kv.1` in the partition `certificates` of `core`), so the first one is stored. The other instance uses it and disables its own key version. A failure in between can leave an unused key version enabled. It is in the log, nothing trusts it, and an operator may disable it after a look at `KeyVaultKeyIdentifier` of `cau.kv.1`.

An instance that found no CA looks again after 30 seconds at the latest. So right after the very first certificate, another instance can refuse it for that long.

**What is trusted.** Only a CA of the configured kind. After a change from `Cosmos` to `KeyVault`, the old CA (`cau.1`) is neither used nor trusted, although it is still stored, and the certificates it signed stop working. They can't be renewed, since a renewal signs in with them: create those machines again, and issue the shared certificates again.

**The public certificate.** `GET v1/access/certificate-authority` is anonymous and answers the CA's certificate as PEM (`sform account ca`, or *Settings*, *Certificate authority* in the admin UI). It only reads. It answers `404` with an `ErrorResponse` (`ErrorCode` `NotFound`) while both certificate kinds are turned off, in the app settings or in the platform, and when no certificate has been issued yet.

**Before you turn certificates on in a deployment that ran an older version**, look for `cau.1` in the partition `certificates` of the container `core`, and delete it. Until December 2026 (424-438), the endpoint created it on its first call, with a readable private key, even while the certificate kinds were off. Look in the database, since the endpoint doesn't tell. Backups keep the document until they expire, but with the kind `KeyVault` nothing trusts it.

## Machine access with client credentials

Storyteller API keys and mTLS certificates work under every user provider. In addition, a project can use **identity provider client credentials** (`ClientCredentials`): the machine exchanges a client ID and secret for a short-lived JWT at the identity provider and sends it as a bearer token.

One identity provider issues machine credentials per deployment, independently of the user provider. `Program.cs` registers it with one of `AddAuthKitMachineAccess`, `AddAzureAdMachineAccess` or `AddKeycloakMachineAccess`. Registering a second one fails at startup. The registered provider then:

* creates, resets and deletes machine credentials for `ClientCredentials` projects;
* validates its machine tokens. `BearerAuthenticationMiddleware` asks it when the user provider's validator rejects a token whose issuer belongs to it.

The common steps for every provider:

```
sform machine machine-auth --credential-kind client-credentials
sform machine create
```

The first command enables only `ClientCredentials`. A project can enable it next to other kinds; `machine create --credential-kind client-credentials` then picks it for one machine. `machine create` prints the client ID (also the machine ID in Storyteller), the client secret (shown once), the token URL and, for Entra ID, the token scope, with a `curl` example and the `STORYTELLER_*` variables of a [pipeline sign-in](#machine-sign-in-for-pipelines). `sform machine reset <id>` replaces the secret and `sform machine delete <id>` removes the provider's client. Both follow the kind the machine was created with, even if the project policy changed since.

Every provider's tokens are checked for the same things:

* the provider's signature (RS256), issuer, audience and lifetime;
* that the project named by the request enables `ClientCredentials`;
* that the project owns the machine.

A token that fails any of these gets 401. API keys and certificates are accepted only for machines of the kinds the project enables, see [Machine authentication policy](#machine-authentication-policy). Scopes come only from what Storyteller put into the client; `roles` or `scp` claims from elsewhere in the provider are dropped. Each operation needs its [scope](#scopes-of-machines) both stored on the machine and carried by the token, under every provider, Entra ID included. So a WorkOS permission or an Entra ID app role added to the client in the provider later grants nothing, and a token without the permission or role of a stored scope gets `403 AccessDenied` for the operations that need it.

### The `MachineAccess` object

Create, get, list, reset and the federation rules `PUT` return a `MachineAccess`. Property names are PascalCase. `Scopes` and `CredentialKind` are the enum names as strings. A null property is left out of the JSON.

Create returns the secret once. Get and list read the stored record: the secret is masked, and the one-time fields are absent. Reset returns that stored record with the new secret in `AccessKey`. A `Federated` machine has no secret and cannot be reset (`400` `MachineAccessNotSupported`); its `FederationRules` and `TokenEndpoint` come with create, get, list and the rules `PUT`. A `Certificate` machine has no key either, so its reset answers `400` `MachineAccessNotSupported` with "A Certificate machine has no key to reset: it renews its certificate itself over mTLS, and deleting the machine revokes its certificate.". A reset of a machine whose kind the deployment turned off answers `409 FeatureNotOffered`.

A reset changes only the secret: the hash of the API key (or the client secret at the identity provider) and the masked `AccessKey`. Every other field of the stored machine stays as it is, including the certificate of a `CertificateAndApiKey` machine, which keeps working. The old API key stops working at once. The new hash is written only while the machine still holds the hash the reset started from, so of two concurrent resets of an API key exactly one wins; the other answers `409 Conflict` with "The API key of the machine access {id} was reset concurrently; reload and retry.", and with "The machine access {id} was changed concurrently; reload and retry." when the machine changed three times in a row while the reset wrote. A certificate renewal that lands during a reset is kept, and the record the reset returns already includes it. A machine deleted during its reset stays deleted, and neither the old nor the new key works. A delete removes the API key first and the document after it, so the reset of an `ApiKey` or `CertificateAndApiKey` machine answers `404` with "The machine access {id} was deleted during its reset." or "The machine access {id} has not been found." whenever the delete lands, and never `200` with a key that does not work. Such a machine that has no API key when the reset reads it (a delete removed the key and has not removed the document yet, or a create failed after its key) answers `404` with "The machine access {id} has no API key to reset; it is being deleted, or its creation failed. Delete it and create a new one." A `ClientCredentials` machine whose delete already removed the application at the identity provider fails there instead.

| Property | Type | Description |
|---|---|---|
| `Id` | string | Machine id, and the `sub` / `azp` the API expects from that machine. An API key, a certificate or a federated machine uses a GUID; a federated machine sends it as `client_id` to the token endpoint. Client credentials use the identity provider's client id: the WorkOS application client id, the Entra appId, or the Keycloak client id `42.sform.{organization}.{project}.{guid}`. |
| `ObjectId` | string | Id used to reset and delete the credential at its source. Same value as `Id` for an API key, a certificate or a federated machine. AuthKit uses the WorkOS application id, Entra ID the application object id, and Keycloak the client's internal id. |
| `AccessKey` | string | Secret. Create and reset return it in full: the structured `2s.` API key, or the client secret for client credentials. A certificate-only or federated machine returns an empty string. Stored copies keep the first three characters and then `***`, or `***` when the value is shorter. |
| `Scopes` | `MachineScope[]` | The [scopes](#scopes-of-machines) of the machine, which decide every operation it may call. Runtime: `AnnotationRead`, `AnnotationWrite`, `ConfigurationRead`, `ConfigurationWrite`, `SecretsRead` and `SecretsWrite`. Management: `ConfigurationTransfer`, `SchemaWrite`, `TemplateWrite`, `AnnotationManage` and `KeyValueManage`. Create adds the read scope of each write scope, and stores the list without duplicates and in this order. A machine with `SecretsRead` receives [key/value secrets](key-values.md#secret-delivery), and one with `SecretsWrite` writes them, unless the project [limits its secrets to other kinds of machines](key-values.md#only-these-machines-get-secrets). Every provider stores and carries the list as requested. The scopes cannot change after creation. |
| `AnnotationKey` | string | Optional [annotation restriction](#annotation-restriction-of-machines): the machine reaches this annotation and its descendants only. Create stores it in canonical form (type code in lower case, empty segments dropped), turns a blank value into null, and answers `400` `InvalidKey` for a key that does not parse. Null means the whole project. |
| `CredentialKind` | `MachineCredentialKind` | `ApiKey`, `Certificate`, `CertificateAndApiKey`, `ClientCredentials` or `Federated`. Chosen at creation from the kinds the project enables (the project default when the request names none) and kept when the policy later changes. |
| `CertificateThumbprint` | string | Thumbprint of the machine's current certificate. Present for `Certificate` and `CertificateAndApiKey`, except a machine that uses a shared certificate, and updated when the certificate is renewed. |
| `Certificate` | string | Base64 PKCS#12 of a newly issued machine certificate. Returned on create. Cosmos keeps no copy, so get, list and reset omit it. |
| `CertificatePassword` | string | Password for that PKCS#12. Returned on create. Cosmos keeps no copy, so get, list and reset omit it. |
| `LastRenewalAt` | date-time | UTC time of the last certificate renewal. Present after the first renewal. |
| `CertificateLifetimeDays` | integer | Lifetime of the machine's certificates in days, chosen at creation. Renewals keep it. Present for `Certificate` and `CertificateAndApiKey` machines created since it is stored. |
| `CertificateNotAfter` | date-time | When the current certificate expires. Present for machines created since it is stored, and updated by renewal. |
| `UsesSharedCertificate` | boolean | `true` for a `CertificateAndApiKey` machine created with `UseSharedCertificate`: it has no certificate, thumbprint, lifetime or expiry of its own, and presents a shared certificate of the project with its API key. Reset renews the API key; there is nothing to renew for the certificate. |
| `TokenEndpoint` | string | Token URL. For client credentials it is returned on create: AuthKit uses `{AuthKitDomain}/oauth2/token`, Entra ID `https://login.microsoftonline.com/{MachineAuth:AzureAd:TenantId}/oauth2/v2.0/token`, Keycloak `{ServerUrl}/realms/{Realm}/protocol/openid-connect/token`; Cosmos keeps no copy, so get, list and reset omit it. For `Federated` it is the project's [token endpoint](#the-token-endpoint), `{MachineAuth:Federation:PublicBaseUrl}/v1/{organization}/{project}/access/token` (without `PublicBaseUrl`, the scheme and host of the request plus `/api`), built on create, get, list and the rules `PUT`. |
| `TokenScope` | string | `scope` form field for the token request. Entra ID sets `api://{Auth:ClientId}/.default` on create. AuthKit and Keycloak leave it empty; their tokens carry the machine's scopes without this parameter. Cosmos keeps no copy, so get, list and reset omit it. Always empty for `Federated`. |
| `FederationRules` | `FederationRule[]` | `Federated` only: the rules a platform token must match, see [Federation rules](#federation-rules). Stored with the machine. |

**Renewing a certificate.** A machine with a certificate of its own renews it with `POST v1/{organization}/{project}/access/machines/{id}/certificate/renew`, presenting its current certificate over mTLS (with its API key too for `CertificateAndApiKey`); `sform account machine renew <id> -c <pfx>` calls it. The window opens `MachineAuth:RenewalWindowDays` (30) days before the certificate expires. The new certificate has the machine's lifetime and works from the next request on ([on another instance](#the-other-kinds-at-the-same-size) normally a moment later); the old one stays valid for `MachineAuth:RenewalOverlapDays` (7) more days, or until it expires or a third of the new certificate's life has passed when that is sooner. Until then the machine cannot renew again (`NotInRenewalWindow`), because it has one previous certificate at a time; only certificates that live less than about 37 days notice it. Both sign the machine in with the scopes and the annotation restriction it has at that moment. The renewal is recorded in the [access audit](access-audit.md) as `MachineCertificateRenewed`, with the machine as the actor. The `200` body is the `CertificateRenewalResult` of the OpenAPI document, without null fields:

| Property | Type | Description |
|---|---|---|
| `Outcome` | string | `Success`, or `AlreadyRenewed` when the presented certificate was already replaced by another renewal and still works (during its overlap). |
| `Pkcs12` | string (`format: byte`) | `Success` only: the new PKCS#12, in base64. The C# SDK reads it into `byte[]`, the TypeScript SDK gives the base64 `string`. The API keeps no copy. |
| `Password` | string | `Success` only: the password of that PKCS#12, returned once. |
| `Thumbprint` | string | `Success` only: the thumbprint of the new certificate. |
| `LastRenewalAt` | date-time | When the certificate was renewed. |
| `Message` | string | `AlreadyRenewed` only: when the certificate was renewed, and that the new certificate went to the first renewing instance. |

A renewal before the window answers `400` with an `ErrorResponse` whose `ErrorCode` is `NotInRenewalWindow` and whose `Message` names when the window opens; a certificate that signs in but is not the machine's own `404` with `NotFound`; a caller that is not the machine of `{id}`, presents no certificate, presents a replaced one after its overlap, or is a machine of a deleted project or organization, `401` without a body; a machine that changed three times in a row while the renewal wrote `409` with `Conflict` (nothing was renewed: the presented certificate is still the current one, retry); and a deployment without the renewal service `501`. The OpenAPI document declares the `400` and the `404` without a body, so the generated clients keep the `ErrorResponse` as the text of the response. Older deployments of the API named the certificate `Certificate` and `CertificatePassword` in the `Success` body and sent no `Outcome`, so the generated SDKs, which read `Pkcs12` and `Password`, got no certificate; `sform` reads both shapes.

### Scopes in the identity providers

A `ClientCredentials` machine carries its [scopes](#scopes-of-machines) in the provider's token: one WorkOS permission, one Entra ID app role or one value of the Keycloak `storyteller_scope` claim per scope. A provider grants exactly the requested scopes, or refuses the creation with `400` before it creates anything.

| Scope | Group | Entra ID app role key | WorkOS permission |
|---|---|---|---|
| `Annotation.Read` | Runtime | `Auth:AppRoles:AnnotationRead` | `storyteller:annotation-read` |
| `Annotation.Write` | Runtime | `Auth:AppRoles:AnnotationWrite` | `storyteller:annotation-write` |
| `Configuration.Read` | Runtime | `Auth:AppRoles:ConfigurationRead` | `storyteller:configuration-read` |
| `Configuration.Write` | Runtime | `Auth:AppRoles:ConfigurationWrite` | `storyteller:configuration-write` |
| `Secrets.Read` | Runtime | `Auth:AppRoles:SecretsRead` | `storyteller:secrets-read` |
| `Secrets.Write` | Runtime | `Auth:AppRoles:SecretsWrite` | `storyteller:secrets-write` |
| `Configuration.Transfer` | Management | `Auth:AppRoles:ConfigurationTransfer` | `storyteller:configuration-transfer` |
| `Schema.Write` | Management | `Auth:AppRoles:SchemaWrite` | `storyteller:schema-write` |
| `Template.Write` | Management | `Auth:AppRoles:TemplateWrite` | `storyteller:template-write` |
| `Annotation.Manage` | Management | `Auth:AppRoles:AnnotationManage` | `storyteller:annotation-manage` |
| `KeyValue.Manage` | Management | `Auth:AppRoles:KeyValueManage` | `storyteller:keyvalue-manage` |

The scope string is the value of the Entra ID app role (an `App.` prefix is allowed), the `PermissionMap` value of the WorkOS slug, and the value in `storyteller_scope`. The slugs are the recommended ones; any slug works once `PermissionMap` maps it. A deployment sets up only the scopes its machines use.

`src/Platform/Storyteller/scripts/Register-MachineScopes.ps1` (PowerShell 7) creates the app roles and the permissions that are missing, and prints the settings:

```
./Register-MachineScopes.ps1 -EntraApplicationId <appId>                   # Entra ID: the API app registration (Auth:ClientId), with az signed in
./Register-MachineScopes.ps1 -WorkOs                                       # WorkOS: with WORKOS_API_KEY, or -WorkOsApiKey sk_…
./Register-MachineScopes.ps1 -EntraApplicationId <appId> -WorkOs -WhatIf   # both, and only show what would be created
```

* `-EntraApplicationId` reads the app registration with `az ad app show`, adds an app role for each scope that has none (the scope string as the value, a new GUID, allowed member type `Application`), and writes the roles back in one `PATCH` through `az rest`, with the existing roles unchanged. It prints `Auth__AppRoles__<MachineScope>=<role id>` for all 11 scopes.
* `-WorkOs` lists the permissions of the environment and creates the missing slugs (`-WorkOsSlugPrefix`, default `storyteller:`). It prints the `PermissionMap` settings as JSON and as environment variables.
* The script can run again: a role whose value is already the scope string (also with `App.`) and a slug that exists are kept. It never changes or deletes anything else, so roles and permissions that are no longer used are deleted by hand. With `-WhatIf` the IDs it prints for new roles are examples.

### AuthKit M2M applications

1. In WorkOS, create an organization for the machines (for example `Storyteller machines`) and note its `org_…` ID.
2. Create one WorkOS permission per machine scope and map it in `PermissionMap`, one slug to exactly one scope string, as in the [table above](#scopes-in-the-identity-providers). `Register-MachineScopes.ps1 -WorkOs` creates the permissions and prints these settings:

   ```json
   "Auth:AuthKit:PermissionMap:storyteller:annotation-read": "Annotation.Read",
   "Auth:AuthKit:PermissionMap:storyteller:annotation-write": "Annotation.Write",
   "Auth:AuthKit:PermissionMap:storyteller:configuration-read": "Configuration.Read",
   "Auth:AuthKit:PermissionMap:storyteller:configuration-write": "Configuration.Write",
   "Auth:AuthKit:PermissionMap:storyteller:secrets-read": "Secrets.Read",
   "Auth:AuthKit:PermissionMap:storyteller:secrets-write": "Secrets.Write",
   "Auth:AuthKit:PermissionMap:storyteller:configuration-transfer": "Configuration.Transfer",
   "Auth:AuthKit:PermissionMap:storyteller:schema-write": "Schema.Write",
   "Auth:AuthKit:PermissionMap:storyteller:template-write": "Template.Write",
   "Auth:AuthKit:PermissionMap:storyteller:annotation-manage": "Annotation.Manage",
   "Auth:AuthKit:PermissionMap:storyteller:keyvalue-manage": "KeyValue.Manage"
   ```

   The host checks the map at startup (see [Scopes for users](#scopes-for-users)): a value that is not exactly one scope string, or two slugs for the same scope, stop it. A new M2M application gets exactly the permission of each of its scopes. When a requested scope has no permission, creation fails with `501` `MachineAccessNotConfigured` before WorkOS is called, for example "No WorkOS permission in Auth:AuthKit:PermissionMap maps to the scope Secrets.Write.". The description of the application names the scopes, for example `organization=acme|project=billing|scopes=AnnotationRead,ConfigurationRead`.
3. Set `Auth:AuthKit:ClientId`, `Auth:AuthKit:AuthKitDomain`, `Auth:AuthKit:MachineOrganizationId` and `Auth:AuthKit:ApiKey` (from Key Vault). `Program.cs` registers AuthKit machine access when the domain and the organization are set. The host then refuses to start without the other two. AuthKit users are not required.

Tokens come from `{AuthKitDomain}/oauth2/token` and are checked as follows:

* `iss` is `AuthKitDomain`, and the keys come from `{AuthKitDomain}/oauth2/jwks`.
* `aud` is the environment client ID (`Auth:AuthKit:ClientId`). WorkOS does not let M2M applications choose it.
* `sub` equals `client_id`, and `org_id` equals `MachineOrganizationId`.
* The `scope` claim is mapped through `PermissionMap`. `DefaultUserScopes` never apply to machines.

Reset mints a new secret and then revokes the old ones (WorkOS allows five per application). `Examples/CustomClientApp` (`dotnet run -- authkit`) shows the exchange in C#.

### Entra ID app registrations

1. The Storyteller API app registration (`Auth:ClientId`) needs one application app role per scope its machines use, with allowed member type `Application`. A role value is what the token's `roles` claim carries, so the value is the scope string (`Annotation.Read`, `Schema.Write`, …); the API strips an `App.` prefix. The role IDs go into `Auth:AppRoles:<MachineScope>`, for example `Auth:AppRoles:AnnotationRead` (see the [table](#scopes-in-the-identity-providers)). `Register-MachineScopes.ps1 -EntraApplicationId` creates the roles and prints these settings.

   Every key is optional. A key that is set must be a GUID, and no two keys may share one, or the host does not start. The keys `Auth:AppRoles:DefaultRead`, `Auth:AppRoles:DefaultReadWrite` and `Auth:AppRoles:SecretsReadWrite` stop the start too, with a message that names the keys to set instead. A machine gets one role per scope, and none is collapsed into another: the application lists them all in `RequiredResourceAccess`, and admin consent assigns each, in the order of the table. Creation answers `501` `MachineAccessNotConfigured` before anything is created in Graph when a requested scope has no role, for example "Machines with the scope Annotation.Write need the app role Auth:AppRoles:AnnotationWrite, which this deployment does not configure.", and when the machine tenant has no service principal of the API application, because then no role can be assigned. The `Notes` of the application name the scopes (`organization=acme|project=billing|scopes=AnnotationRead,ConfigurationRead`).
2. Set `MachineAuth:AzureAd:TenantId` to the directory where machine app registrations are created. `Auth:TenantId` and `Auth:ClientId` must be set too, also when users sign in with AuthKit.
3. The Functions identity (`DefaultAzureCredential`) needs Microsoft Graph permissions to create applications and service principals and to assign app roles.
4. Use `services.AddAzureAdMachineAccess(context.Configuration)` in `Program.cs`.

The machine ID is the appId. Tokens come from `https://login.microsoftonline.com/{MachineAuth:AzureAd:TenantId}/oauth2/v2.0/token` with `scope=api://{Auth:ClientId}/.default`. They are checked like Entra user tokens (audience `api://{ClientId}` or `{ClientId}`, a Microsoft issuer), and `azp` / `appid` must name a different application than the API. Reset removes the generated secrets and adds a new one.

### Keycloak confidential clients

1. Configure the `Keycloak` section:
   * `ServerUrl` and `Realm`, the realm where machine clients are created;
   * `Audience`, default `storyteller`;
   * admin access, either `AdminClientSecret` for a client in `AdminRealm` (default `master`, client `AdminClientId`, default `admin-cli`) or `AdminUsername` with `AdminPassword`.
2. Use `services.AddKeycloakMachineAccess(context.Configuration)` in `Program.cs`.

Each machine client has a service account and two protocol mappers:

* an audience mapper adds `Audience` to `aud`;
* a hardcoded claim mapper adds `storyteller_scope` with the scope strings of the machine's [scopes](#scopes-of-machines), separated by spaces.

The attribute `42.scopes` and the description of the client name the scopes by their enum names (`organization=acme|project=billing|scopes=AnnotationRead,ConfigurationRead`). Keycloak needs no setting for them.

The machine ID is the `clientId` (`42.sform.…`). Tokens come from `{ServerUrl}/realms/{Realm}/protocol/openid-connect/token` and are checked as follows:

* `iss` is `{ServerUrl}/realms/{Realm}`, and the keys come from the realm's OpenID metadata (HTTP is allowed only for a local server).
* `aud` contains `Audience`.
* The token is a service account's: it has a `client_id` (or `clientId`) claim, or a `preferred_username` that starts with `service-account-`. Client-credentials tokens always are. A person's token of the realm is never a machine, whatever its `azp`.
* `azp` is the machine.

When users sign in with Keycloak too (`Auth:Provider` `Keycloak`), the user validator is asked first; see [How Keycloak tokens are checked](#how-keycloak-tokens-are-checked).

Reset regenerates the client secret.

## Annotation restriction of machines

A machine created with an `AnnotationKey` K is restricted to K. It reaches K and the descendants of K, in every view of its project, with what its [scopes](#scopes-of-machines) allow. The rule is the one of the [inheritance graph](inheritance.md): a machine restricted to the execution `exe.northwind.invoicing.prod` reaches that execution and its units of execution `uxe.northwind.invoicing.prod.*`, and a machine restricted to the subject `sbt.northwind` reaches its contexts, usages, executions and units of execution.

| Operation | Restricted machine |
| --- | --- |
| Annotations (with their history and descendants), configurations (raw, resolved, versions, diffs, version restores, the diff to another view), annotation schemas and descendant-type schemas (their version restores included), and the combined schema definition of K or a descendant | Allowed |
| The same for an ancestor, a sibling or another branch of K | `403` |
| Bulk create (`POST …/annotations`), lookup and restore of deleted annotations | Allowed when every key of the body is K or a descendant, otherwise `403`; bulk create and restore need `Annotation.Write` and `Annotation.Manage` |
| Lists of annotations, deleted annotations, configurations and schemas, compact bulk create (`…/annotations/simple`), type-level schemas and templates (their version restores included), export and import of a view, key/values, the key/value policy and recipients | `403`: the operation spans the whole project |
| The views of the project (`GET …/views`), the [project settings](access.md#project-settings) (`GET …/settings`) and the binding catalog | Allowed: they hold no annotation data |

A refusal is `403` with `ErrorCode` `AnnotationRestricted`. It comes before any read, so it does not tell whether the annotation exists. A key that does not parse is outside of the restriction.

Inside K, every operation still needs its scopes: a read of an annotation needs `Annotation.Read`, a bulk create, a soft delete and a restore need `Annotation.Write` and `Annotation.Manage`, and an annotation or descendant-type schema write or version restore needs `Configuration.Write` and `Schema.Write`. The restriction is checked before the scopes, so a restricted machine gets `AnnotationRestricted` for an operation of the whole project, such as a transfer or a template write, whatever its scopes.

The ancestors of K, and the other parents of its descendants (the unit `unt.invoicing.export` of the unit of execution `uxe.northwind.invoicing.prod.export`, for example), still reach the machine through the effective and resolved configurations, and the resolved configuration is the only way a restricted machine gets key/values. Creating or restoring an annotation inside K also creates or restores its missing ancestors, as for every caller; the answers of a bulk create and of a restore leave the annotations outside K out.

The restriction is read from the machine's document in the same point read that checks its membership, so it holds for every credential kind and costs nothing extra. Tokens and certificates carry no annotation claim. A stored key that does not parse (machines created before the key was validated) restricts the machine to nothing. A restricted machine that has `Configuration.Write` can still bind any key/value of the view into the configuration of K; give a machine that only reads no write scope: `Configuration.Read`, with `Secrets.Read` when it needs secret values.

## Functions open to machines

A machine may call only the functions that are open to machines. The API refuses every other function before it runs, in every build, whatever the credentials carry. Closed is the default: a new function refuses machines until somebody opens it.

Each HTTP function says who may call it with exactly one mark next to `[Function]` (`Api.Functions/src/Security/`):

| Mark | For a machine |
|---|---|
| `[MachineAllowed]` | It may call the function. The mark grants nothing: the handler still checks the machine, its [scopes](#scopes-of-machines) and its [annotation restriction](#annotation-restriction-of-machines). |
| `[UserOnly]` | `403 AccessDenied` with "Only users may call this operation; machines cannot." |
| `[UserOnly("…")]` | `403 AccessDenied` with the function's own text, for example "Changing the project settings needs a user with the Administrator role." |

**The middleware.** `MachineAllowListMiddleware` lets a request with a machine identity pass only to a function marked `[MachineAllowed]`. `FunctionCallers` reads the marks once from the assembly; a function without a mark, or with both, is closed. A refusal is logged as a warning with the function and the machine. The Functions host names the function, so a request cannot choose the name. Users, people who act through an [actor](#restrictions-of-actors), anonymous requests, timers and queues have no machine identity and pass unchanged.

`UseApiMiddlewares` (`Api.Functions/src/ApiMiddlewares.cs`) registers the middlewares of the API in this order:

1. `SentryScopeMiddleware`, only while [error reporting](error-reporting.md) is on;
2. `ExceptionHandlingMiddleware`, which answers what the others throw;
3. `TransportSecurityMiddleware`;
4. `RouteNameMiddleware` ([the names in the route](access.md#names), for every caller, before any credential is read);
5. `MachineAuthenticationMiddleware` (API keys and certificates);
6. `BearerAuthenticationMiddleware` (users, client credentials and Storyteller tokens);
7. `MachineAllowListMiddleware`;
8. `ActorRestrictionMiddleware` (the restrictions [`ReadOnly` and `ReadOnlyWithoutConsent`](#restrictions-of-actors)).

A new middleware is registered there too, not in `Program.cs`: `ApiMiddlewaresTests` checks the order, and the tests of the pipeline run what the method registers.

**What is open.** The functions that need a scope, the renewal of a machine certificate, and the anonymous functions (the token endpoints, the discovery documents, the machine certificate authority, the running build, the configuration of the clients). An anonymous function needs the mark because the API authenticates whatever credentials a request brings: `sform account ca` sends the API key of its machine, and still gets the certificate. The four functions of the OpenAPI extension (the document and its UI) cannot carry a mark, so `FunctionCallers.OfOpenApiExtension` lists them by name.

**What the handlers still check.** The allow-list only decides whether a machine may call the function at all. These checks are the only ones of their kind, so a handler must keep them:

| Check | Where |
|---|---|
| The project of the credentials, the machine document, the credential policy, the [deletion](access.md#deletion) of the organization or project, the annotation restriction and the scopes | `CheckAccessTo*Async` in every function that needs a scope |
| The right to read or write secrets | The key/value functions and the resolved configuration |
| A mode for users only of a function open to machines | `GetViews` with `discover=true` or `includeDeleted=true`, `DeleteKeyValue` with `permanent=true` |
| That the caller is the machine of the certificate | `PostRenewCertificate` |
| That a user's token acts for a user (`User.Impersonation`, `401`) | `EnsureUser` and `CheckUserAccessTo*Async` in the functions for users only |

`EnsureUser`, `CheckUserAccessTo*Async` and `KeyValueAuthorization.CheckAdministratorAsync` also refuse a machine. In a function marked `[UserOnly]` that refusal is the second line: it holds even without the middleware.

**A new function** needs:

1. One mark. Without it, or with both, `FunctionCallersTests` fails and names the function. Mark it `[UserOnly]` unless a machine has a reason to call it.
2. The check in the handler: `CheckAccessTo*Async` with the scopes of the operation when it is open to machines, `EnsureUser` or `CheckUserAccessTo*Async` when it is not. A text of its own is one constant for the mark and for the handler.
3. Its line in the tables of the tests: who may call it in `OpenApiExportTests`, which compares its tables with the marks, and how it names its tenant in `TenantRoutes`. So opening a function to machines always takes two edits, the mark and the table.

The OpenAPI document takes the machine credentials of an operation from the same marks (see [OpenAPI and Swagger UI](#openapi-and-swagger-ui)).

## Scopes of machines

A machine has one list of scopes, `Scopes`, and they decide what it may do in the [functions open to machines](#functions-open-to-machines): machines have no role. Scopes describe machines, roles describe people. Users have no data scopes; their token needs `User.Impersonation`, and their role decides (see [401 and 403](#401-and-403)).

The scopes come in two groups. The **runtime** scopes are the reads and the per-document writes of annotations, configurations and key/values. The **management** scopes are bulk and structural operations, on top of their runtime scope.

| Scope | `MachineScope` | Group | Operations |
|---|---|---|---|
| `Annotation.Read` | `AnnotationRead` | Runtime | The reads of annotations: lists, single annotations, descendants, history, and deleted annotations with their lookup ([annotation-lifecycle.md](annotation-lifecycle.md#api)) |
| `Annotation.Write` | `AnnotationWrite` | Runtime | The write and the patch of one annotation (`PUT`, `POST` and `PATCH …/annotations/{key}`) |
| `Configuration.Read` | `ConfigurationRead` | Runtime | The reads of configurations (raw, resolved, versions, diffs, composition), schemas, templates, key/values with their policy and recipients ([key-values.md](key-values.md#who-may-do-what)), and the binding catalog |
| `Configuration.Write` | `ConfigurationWrite` | Runtime | The writes, patches, deletes and version restores of configurations, and the writes and soft deletes of key/values |
| `Secrets.Read` | `SecretsRead` | Runtime | The values of key/value secrets: in a resolved configuration, a reveal, a secret version or diff, and an export with secrets ([key-values.md](key-values.md#secret-delivery)) |
| `Secrets.Write` | `SecretsWrite` | Runtime | The writes of secrets: a secret level on a write, the soft delete of a secret key, a protect, and the restore or import of secret keys |
| `Configuration.Transfer` | `ConfigurationTransfer` | Management | The export and import of a view, with the reads of their jobs and the archive download ([export-import.md](export-import.md#access)); the export and import of key/values ([key-values.md](key-values.md#who-may-do-what)) |
| `Schema.Write` | `SchemaWrite` | Management | The writes, deletes and version restores of type, annotation and descendant-type schemas ([definitions.md](definitions.md#http)), and the import of schemas into a view |
| `Template.Write` | `TemplateWrite` | Management | The writes (`POST` and `PUT`), patches, deletes and version restores of templates ([templating.md](templating.md)), and the import of templates into a view |
| `Annotation.Manage` | `AnnotationManage` | Management | The bulk create of annotations (`POST …/annotations` and `…/annotations/simple`), their soft delete and their restore ([annotation-lifecycle.md](annotation-lifecycle.md#api)), and the import of annotations into a view |
| `KeyValue.Manage` | `KeyValueManage` | Management | The protect and the bulk restore of key/values ([key-values.md](key-values.md#who-may-do-what)) |

The API, Cosmos, the SDKs and the settings keys use the enum names (`AnnotationRead`). Tokens, claims, the identity providers and the error messages use the scope strings (`Annotation.Read`).

* **Each operation names its scopes.** A read needs its `….Read` scope and a write its `….Write` scope. A management operation needs its runtime scope and its management scope, for example `Configuration.Write` and `Schema.Write` for a schema write, or `Annotation.Write` and `Annotation.Manage` for a bulk create. The list of views (`GET …/views`) and the project settings (`GET …/settings`) take either read scope, `Annotation.Read` or `Configuration.Read`. Secret values also need `Secrets.Read`, and secret writes `Secrets.Write`, and the project must [give its secrets to this kind of machine](key-values.md#only-these-machines-get-secrets), as it does by default.
* **Write implies read, once, at creation.** Create adds `Annotation.Read` to `Annotation.Write`, `Configuration.Read` to `Configuration.Write` and `Secrets.Read` to `Secrets.Write`, and stores both. Nothing is added later, at request time. `Secrets.*` imply no `Configuration.*` scope, so a machine that reads secret values also needs `Configuration.Read`. Management scopes imply nothing.
* **A management scope adds to the runtime scopes and never replaces them.** Each operation still needs its runtime scope and its secret rights, and the [annotation restriction](#annotation-restriction-of-machines) still applies. A key/value protect needs `Configuration.Write`, `KeyValue.Manage` and `Secrets.Write`. A machine needs at least one runtime scope, or creation answers `400`.
* **One transfer scope covers both directions.** The scopes of the included kinds set the direction: an export of a view needs the read scope of each included kind (`Annotation.Read` for annotations, `Configuration.Read` for schemas, templates and configurations), an import the scopes of its direct writes. So `Annotation.Read`, `Configuration.Read` and `Configuration.Transfer` export and cannot import. A key/value export needs `Configuration.Read` (and `Secrets.Read` with secrets), an import `Configuration.Write` (and `Secrets.Write` for secret items).
* **An import of a view is no way around a management scope.** It writes what the direct routes write, so it needs their scopes for each included kind: `Annotation.Write` and `Annotation.Manage` for annotations (it creates them in bulk and re-creates deleted ones), `Configuration.Write` and `Schema.Write` for schemas, `Configuration.Write` and `Template.Write` for templates, and `Configuration.Write` for configurations ([export-import.md](export-import.md#access)). A machine with `Configuration.Write` and `Configuration.Transfer` alone imports only configurations.

**The check.** A function that is not open to machines refuses the machine as soon as its credentials are checked, before the function runs (`403 AccessDenied`, see [Functions open to machines](#functions-open-to-machines)). Every operation of a project that a machine may call, except the renewal of its certificate, names its scopes in the project check it already makes (`CheckAccessToProjectAsync`, `CheckAccessToAnnotationAsync`, `CheckAccessToAnnotationsAsync` or `CheckAccessToProjectMetadataAsync` of `HttpRequestDataExtensions`), which reads the machine's document anyway. For a machine, the checks run in this order:

1. the names of the route's organization and project (`400 InvalidName`; `RouteNameMiddleware` checks them, and the view, before any credential);
2. the project of the credentials, exactly the route's (`401`, before anything of the route's project is read; not for a client-credentials token, which names none);
3. the machine document (`401` without it; a federated machine also gets its kind checked, `401`);
4. the credential policy (`401`);
5. the annotation restriction (`403 AnnotationRestricted`);
6. each scope of the operation, the runtime scope first (`403 AccessDenied`).

Each scope must be:

* **Stored.** The machine's `Scopes` contain it. Otherwise: "This operation needs the scope Annotation.Write, which the machine was not created with."
* **Carried.** The credentials of the request carry its scope string. Otherwise: "This operation needs the scope Annotation.Write, which the credentials of the machine do not carry." This is a Storyteller token that asked for a subset, or a client-credentials token without the permission or app role.

The routes of the export and the import of a view, the reads of their jobs included, are the exception. Their project check names only `Configuration.Transfer`, so that scope is checked first. The scopes of the included kinds come after it, the management scopes of an import among them, on the scopes that are stored and carried, with their own message, for example "Missing scope for annotations in include: exporting them needs Annotation.Read." or "Missing scope for schemas in include: importing them needs Configuration.Write and Schema.Write." (see [export-import.md](export-import.md#access)).

The list of views and the project settings name both read scopes, for example "This operation needs one of the scopes Annotation.Read or Configuration.Read, which the machine was not created with." The machine document is the source of truth, and the credentials can only narrow it: a scope the credentials carry but the machine does not store grants nothing. A missing scope is `403`, not `401`: the machine is authenticated, and signing in again does not help. The check runs in every build, Debug (`DEV_AUTH`) included. Users are not affected by it.

**Secret rights.** A machine receives secret values only with `Secrets.Read`, and writes secrets only with `Secrets.Write`, each stored and carried, in every build. When the project gives its secrets only to other kinds of machines, both rights are withheld. `403 MtlsRequired` or `FederationRequired`, and the header `X-2S-Secrets-Withheld`, then name the setting, only for a right the machine has: a machine without `Secrets.Write` gets `403 AccessDenied` for a secret write, whatever the setting. See [Only these machines get secrets](key-values.md#only-these-machines-get-secrets).

**Routes for users only.** Every function that is not [open to machines](#functions-open-to-machines) refuses them: accounts and the [agreements](access.md#agreements), access points, the type and the [features](plans.md#reading-the-features) of an organization, projects, the [deletion](access.md#deletion) of organizations, projects and views with its reads, the [exhibition](access.md#exhibition), members, invitations, [write consents](access.md#write-consents), the access audit, the management of machines, shared certificates, trusted issuers and federation rules, the key/value Administrator operations, the permanent delete of an annotation, creating and updating views, and changing the [project settings](access.md#project-settings) (`PUT` and `PATCH …/settings`). They refuse every machine in every build, whatever its credentials carry, `User.Impersonation` included: `403 AccessDenied` with "Only users may call this operation; machines cannot.", or the route's own message, such as "Changing the project settings needs a user with the Administrator role.". Three modes of functions that are open to machines refuse them the same way, in the handler: the discovery of views (`GET …/views?discover=true`), the list with the deleted views (`includeDeleted=true`) and the permanent delete of a key/value (`permanent=true`). The renewal of a machine certificate is for machines only, and needs no scope.

**How the credentials carry them:**

| Kind | Carried in |
|---|---|
| `ApiKey`, `Certificate`, `CertificateAndApiKey` | One `roles` claim per scope string. They come from the machine access document, for an API key and for a certificate. A machine without scopes gets `401`. |
| `ClientCredentials` | The provider's token, set up when the machine is created: per scope one AuthKit permission mapped in [`PermissionMap`](#authkit-m2m-applications), one [Entra ID app role](#entra-id-app-registrations), or one value of the [Keycloak](#keycloak-confidential-clients) `storyteller_scope` claim (see [Scopes in the identity providers](#scopes-in-the-identity-providers)). A provider that cannot carry a requested scope refuses the creation with `400`. |
| `Federated` | The `scope` of the [Storyteller token](#storyteller-tokens). An exchange without `scope` gets every scope of the machine. A job that needs `Configuration.Transfer` on some runs only asks for it on those runs and leaves it out on the others. |

**Who manages a machine.** The creator of a machine can use its credentials, so a machine's scopes may not exceed what its creator may do or give. A Contributor must not reach secrets or management scopes through the credentials of an existing machine either:

| Operation | Runtime scopes without secrets | With a `Secrets.*` scope | With a management scope |
|---|---|---|---|
| Create (`POST v1/{organization}/{project}/access/machines`) | `Contributor` | `ContributorWithSecrets` | `Administrator` |
| Reset (`PUT …/access/machines/{id}`), which returns a new secret | `Contributor` | `ContributorWithSecrets` | `Administrator` |
| Replace the federation rules (`PUT …/access/machines/{id}/federation-rules`), which decide which workload gets the machine's tokens | `Contributor` | `ContributorWithSecrets` | `Administrator` |
| Delete (`DELETE …/access/machines/{id}`), which stops whatever runs with the machine's scopes | `Contributor` | `ContributorWithSecrets` | `Administrator` |
| Get, list | `Contributor` | `Contributor` | `Contributor` |

Create checks the requested scopes together with the read scopes it adds. Reset, the rules `PUT` and the delete read the stored machine first, in one point read; a machine that does not exist gets the usual answer of the route (the delete `404`). A role below the one needed answers `403 AccessDenied` with "No Administrator access to 'acme.billing'." or "No ContributorWithSecrets access to 'acme.billing'.". These are role checks of users, so Debug builds (`DEV_AUTH`) skip them. Through an actor under `NoSecretReveal`, create, reset and the rules `PUT` of a machine with a `Secrets.*` scope answer `403 ActorRestricted` after the role check, in every build; the delete does not (see [Restrictions of actors](#restrictions-of-actors)).

**Typical machines.** The admin UI offers these as presets in **New machine**. A preset fills in the scopes, which can then be changed; nothing about presets is sent or stored. `sform account machine create` gives the runtime reader by default and the CI writer with `-w`.

| Machine | `Scopes` | Created by |
|---|---|---|
| Runtime reader | `Annotation.Read`, `Configuration.Read` | `Contributor` |
| Runtime with secrets | `Annotation.Read`, `Configuration.Read`, `Secrets.Read` | `ContributorWithSecrets` |
| CI writer (per-document writes) | `Annotation.Read`, `Annotation.Write`, `Configuration.Read`, `Configuration.Write` | `Contributor` |
| Git sync of a view (imports every kind) | The scopes of the CI writer, `Configuration.Transfer`, `Schema.Write`, `Template.Write`, `Annotation.Manage` | `Administrator` |
| Backup | `Annotation.Read`, `Configuration.Read`, `Configuration.Transfer` | `Administrator` |
| Schema and template deployer | `Configuration.Read`, `Configuration.Write`, `Schema.Write`, `Template.Write` | `Administrator` |

Other machines pick their scopes one by one, for example `Annotation.Write` and `Annotation.Manage` for annotation provisioning or clean-up, or `Configuration.Write`, `Secrets.Write` and `KeyValue.Manage` for the re-protection of key/values; creation adds the read scopes.

```json
POST v1/acme/billing/access/machines
{ "Organization": "acme", "Project": "billing", "Scopes": [ "AnnotationWrite", "ConfigurationWrite", "ConfigurationTransfer", "SchemaWrite", "TemplateWrite", "AnnotationManage" ] }
```

This creates a git sync machine, and the response carries `"Scopes": [ "AnnotationRead", "AnnotationWrite", "ConfigurationRead", "ConfigurationWrite", "ConfigurationTransfer", "SchemaWrite", "TemplateWrite", "AnnotationManage" ]`.

`sform account machine create` picks the scopes with these options:

* `-r|--read-only`: `Annotation.Read` and `Configuration.Read`.
* `-w|--write`: the same, plus `Annotation.Write` and `Configuration.Write`.
* `--scope <scope>`: any of the 11 scopes. The option is repeatable or takes values separated by commas, and accepts the enum name, the scope string or kebab case, in any case (`SecretsRead`, `Secrets.Read`, `secrets-read`).
* `-m|--manage <scope>`: a management scope, in the same forms. A runtime scope there is refused with a hint to use `--scope`.

The command sends the union of the options. When it holds no runtime scope, the scopes of `-r` are added, so `machine create` alone, or with only `-m`, gives a runtime reader. The server adds the read scopes of the write scopes. An unknown value prints the allowed names and exits with `2` before any request. The printed machine shows `Scopes` and `CredentialKind` by their names, and the machine list (`sform account machine`) has the columns `Id`, `Scopes` (the runtime scope strings), `Kind`, `Secret`, `RestrictionTo` and `Management` (the management scope strings).

```
sform account machine create                                                          # a runtime reader
sform account machine create -r --scope secrets-read                                  # a runtime reader with secrets (ContributorWithSecrets)
sform account machine create -m configuration-transfer                                # a backup machine: the runtime reader and Configuration.Transfer
sform account machine create -w -m configuration-transfer,schema-write,template-write,annotation-manage   # a git sync machine: the CI writer and the management scopes of an import of every kind
sform account machine create --scope configuration-write,schema-write,template-write   # a schema and template deployer
```

**Limits:**

* The management scope of a bulk create limits what one call reaches, not what a runtime machine can do one key at a time. `SetAnnotation` (`PUT …/annotations/{key}`) needs only `Annotation.Write`: it still creates keys one by one, with their missing ancestors, and re-creates deleted ones.
* `ProtectKeyValues` only moves keys between the server-side levels. `SetKeyValue` with `Secrets.Write` still changes the level of one key, and a write to a deleted key re-creates it. The soft delete of one key/value stays runtime too: it touches one key, while the delete of an annotation takes its descendants with it.
* The scopes of a machine cannot change once it is created.

**Existing machines.** Machines created before this list of scopes have no `Scopes`. Nothing migrates them, and they keep no access: an API key or a certificate gets `401`, a `Federated` machine gets no token (`invalid_scope`), and a `ClientCredentials` machine gets `403` for every operation. The WorkOS applications and Keycloak clients that a provider created for them keep their old permissions and claims. To move a pipeline:

1. A user with the role its scopes need creates a new machine. For `ClientCredentials`, the provider maps every scope first: the AuthKit `PermissionMap` or the Entra ID app roles, which `Register-MachineScopes.ps1` creates (see [Scopes in the identity providers](#scopes-in-the-identity-providers)).
2. The pipeline switches to the credentials of the new machine.
3. The old machine is deleted.

No endpoint edits a machine, so the same steps change the scopes of a machine.

## Machine access with workload identity federation

A `Federated` machine has no secret. A workload that already holds a token of its platform (a GitHub Actions or Vercel OIDC token, a Kubernetes service account token, an Azure managed identity token, an AWS or Google Cloud identity token) exchanges it at the project's **token endpoint** ([RFC 8693](https://www.rfc-editor.org/rfc/rfc8693)) for a short-lived **Storyteller token**, and calls the API with `Authorization: Bearer <storyteller token>` until it expires.

```
workload ──(1) platform token (GitHub, K8s, Vercel, Entra, AWS, Google)──▶ POST v1/{organization}/{project}/access/token
                                                                              │ client_id = machine id
                                                                              │ verify with the trusted issuer's keys
                                                                              │ match one of the machine's federation rules
workload ◀─(2) Storyteller token (at+jwt, 15 min, machine scopes)────────────┘
workload ──(3) Authorization: Bearer <storyteller token>──▶ any machine-accessible API
```

Trust is split in two:

* **Trusted issuers** belong to the project and are managed by its Administrators. Each names an OIDC issuer, where its keys come from, and claims every token of that issuer must carry (for example the id of the company's GitHub organization).
* **Federation rules** belong to the machine and are managed by Contributors, like the machine itself; the rules of a machine with a secrets scope need `ContributorWithSecrets`, and those of a machine with a management scope an Administrator (see [Scopes of machines](#scopes-of-machines)). A rule picks a trusted issuer and pins the token's `aud`, `sub` and further claims.

The platform token never reaches the regular API. Discovery, key retrieval and rule matching run once per exchange, not on every call. The request names its project and machine, so an issuer the project does not trust never causes a fetch. Azure managed identity tokens are Entra tokens; sent to the API directly, the Entra validator would take them for `ClientCredentials` machines, so they go through the exchange like every other platform token. Every call with a Storyteller token still reads the machine, so deleting the machine cuts it off at once.

Setting up a federated machine:

1. An Administrator enables `Federated` in the [machine authentication policy](#machine-authentication-policy), next to other kinds if needed.
2. An Administrator adds a [trusted issuer](#trusted-issuers).
3. A Contributor creates the machine with `CredentialKind` `Federated`, its `Scopes` and its [federation rules](#federation-rules); a `ContributorWithSecrets` when it gets a secrets scope, an Administrator when it gets a management scope. The response carries the machine id and the `TokenEndpoint`, and no secret.
4. The workload gets a platform token with the rule's audience, [exchanges it](#the-token-endpoint) with `client_id` = the machine id, and calls the API with the Storyteller token. [Setting up a platform](#setting-up-a-platform) shows each platform.

```json
PUT v1/access/points/acme.billing/machine-authentication
{ "EnabledCredentialKinds": [ "ApiKey", "Federated" ], "CredentialKind": "ApiKey" }

PUT v1/acme/billing/access/issuers/github
{ "Issuer": "https://token.actions.githubusercontent.com",
  "RequiredClaims": { "repository_owner_id": [ "65" ] },
  "Description": "GitHub Actions of the acme organization" }

POST v1/acme/billing/access/machines
{ "Organization": "acme", "Project": "billing", "Scopes": [ "AnnotationRead" ], "CredentialKind": "Federated",
  "FederationRules": [ { "Issuer": "github",
                         "Audience": "https://api.example.com/api/v1/acme/billing/access/token",
                         "Subject": "repo:acme@65/billing@74:environment:production",
                         "Claims": { "repository_id": [ "74" ] } } ] }
```

The same with `sform` (the machine commands live under `sform account machine`, alias `agent`; `-p <organization>.<project>` picks another project):

```
sform account machine machine-auth -k api-key -k federated -d api-key
sform account machine issuer set github --issuer https://token.actions.githubusercontent.com --require-claim repository_owner_id=65 --description "GitHub Actions of the acme organization"
sform account machine create --issuer github --audience https://api.example.com/api/v1/acme/billing/access/token --subject repo:acme@65/billing@74:environment:production --claim repository_id=74
```

* `machine create` with `--issuer` (a trusted issuer's name), `--audience`, `--subject` and any `--claim key=value` creates a `Federated` machine with one rule; the rule options imply `-k federated`. `--audience` is the machine's `TokenEndpoint`, except for Azure, where it is the `aud` of the Storyteller app registration's tokens: `<appId>` with `requestedAccessTokenVersion` 2, `api://<appId>` with 1 (see [Azure managed identity](#azure-managed-identity)). `--rules-file <path>` takes a JSON array of rules instead, the body of the [rules `PUT`](#federation-rules); its strings are sent as written. A repeated `--claim` key adds an accepted value, and the key may be a JSON pointer (`--claim /kubernetes.io/namespace=billing`). `-k federated` without rules, rule options with another kind, both a file and rule options, an incomplete rule, or a rules file with a property other than `Issuer`, `Audience`, `Subject` and `Claims` (a misspelled `Claim`) or with a value that is not a JSON string (`[ true ]` as a claim value) fail before any request; the server validates the rules themselves and its `400` message is printed. The output shows the machine id (the `client_id` of an exchange), its `TokenEndpoint`, the rules and a `curl` exchange, and no secret. Then come the variables of a [pipeline sign-in](#machine-sign-in-for-pipelines): `STORYTELLER_ENDPOINT`, `STORYTELLER_PROJECT`, `STORYTELLER_CLIENT_ID` and `STORYTELLER_TOKEN_FILE=<file with the platform token>`, with a note that a GitHub Actions job with `permissions: id-token: write` leaves out the file, a note that an Azure host with a managed identity sets `STORYTELLER_MANAGED_IDENTITY_RESOURCE=api://<appId>` instead of the file (and `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` for a user-assigned identity), and the optional `STORYTELLER_SUBJECT_TOKEN_TYPE` and `STORYTELLER_TOKEN_SCOPE`. `STORYTELLER_ENDPOINT` is the `TokenEndpoint` without its `/v1/{organization}/{project}/access/token`, and `STORYTELLER_PROJECT` is printed in the case the command named the project in, which is the case the server built the endpoint with. So the endpoint `sform` builds equals the `TokenEndpoint` byte for byte, even when `PublicBaseUrl` names another host than `general.baseUrl`. When the `TokenEndpoint` is missing or ends differently, `general.baseUrl` is printed, with a note that the rule's audience must then be `{STORYTELLER_ENDPOINT}/v1/{organization}/{project}/access/token`.
* `machine rules <id>` shows the machine's rules. With the same rule options or `--rules-file` it replaces them.
* `machine issuer` (or `machine issuer list`, alias `issuers`) lists the trusted issuers. `machine issuer set <name> --issuer <iss>` creates or replaces one and, like the issuer `PUT`, clears what it does not set. Its keys come from discovery, from `--jwks-uri <url>` (`JwksUri`), or from `--jwks-file <path>`, whose content is stored as `Jwks` (for example the output of `kubectl get --raw /openid/v1/jwks`). `--max-lifetime <seconds>` (60 to 90,000; 3,600 when left out), a repeatable `--require-claim key=value` and `--description <text>` set the rest. `machine issuer delete <name>` deletes one.
* `machine reset <id>` of a `Federated` or a `Certificate` machine prints the server's `400` message and its error code, `MachineAccessNotSupported`. A reset that lost to another reset of the same machine prints the server's `409` message, and the reset of a machine deleted meanwhile its `404` message; neither prints a key. `machine list` shows `–` instead of a secret for federated machines, and for certificate machines, which have none either.

| Method and route | Role | Body and response |
|---|---|---|
| `GET v1/{organization}/{project}/access/issuers` | `Contributor` | `FederatedIssuer[]` |
| `GET v1/{organization}/{project}/access/issuers/{name}` | `Contributor` | `FederatedIssuer`; `404` |
| `PUT v1/{organization}/{project}/access/issuers/{name}` | `Administrator` | `FederatedIssuer` (the route name wins over `Name`) → `200 FederatedIssuer`; `400`, `409` |
| `DELETE v1/{organization}/{project}/access/issuers/{name}` | `Administrator` | `200`; `404` |
| `PUT v1/{organization}/{project}/access/machines/{id}/federation-rules` | `Contributor`; `ContributorWithSecrets` for a machine with a secrets scope, `Administrator` for one with a management scope | `FederationRule[]` → `200 MachineAccess`; `400`, `404`, `409` (the machine changed concurrently twice) |
| `POST v1/{organization}/{project}/access/token` | anonymous | [The token endpoint](#the-token-endpoint) |

The management routes are for users only, like the machine routes: they need `User.Impersonation` and the role on `{organization}.{project}`, and a machine gets `403` there in every build. Contributors read issuers to write rules, but only Administrators decide which issuers the project trusts. Replacing an existing trusted issuer through an actor under `NoSecretReveal` answers `403 ActorRestricted` after the role check (see [Restrictions of actors](#restrictions-of-actors)).

Both `PUT`s take a JSON body. An empty body or `null` is validated as an issuer without `Issuer` (`"The issuer is required."`) or as no rules (`"A Federated machine needs at least one federation rule."`), and a body that is not an issuer or a list of rules answers `400` `InvalidFederation` as well.

`GET` and `DELETE` of a trusted issuer that does not exist answer `404` with no body, like `GET` and `DELETE` of a machine.

### Trusted issuers

Creating, changing and deleting a trusted issuer is recorded in the [access audit](access-audit.md) (`FederatedIssuerCreated`, `FederatedIssuerUpdated`, `FederatedIssuerDeleted`) in the same transaction, with the issuer's settings, the number of its keys and a thumbprint of the key set, never the keys.

| Property | Type | Description |
|---|---|---|
| `Name` | string | Project-unique name: 1 to 63 lower-case letters, digits or hyphens, starting and ending with a letter or a digit. The route segment, and what rules reference. |
| `Issuer` | string | The exact `iss` of the platform's tokens, 1 to 512 characters, compared ordinally: case and a trailing `/` matter. Cannot change once created. |
| `KeySource` | `FederatedIssuerKeySource` | Where the public keys come from. `Discovery` (default): `{Issuer}/.well-known/openid-configuration`, then its `jwks_uri`. `JwksUri`: the key set at `JwksUri`, for an issuer whose keys are public but whose discovery document is not (a Kubernetes cluster with `--service-account-jwks-uri`). `Jwks`: the stored `Jwks`; nothing is fetched (self-managed Kubernetes). |
| `JwksUri` | string | Required for `JwksUri`, refused otherwise. |
| `Jwks` | string | Required for `Jwks`, refused otherwise. The JSON Web Key Set as JSON text, at most 16 KiB, with 1 to 10 public RSA or EC keys, each with its own `kid`. Private members (`d`, `p`, `q`, `dp`, `dq`, `qi`, `k`) are refused. |
| `MaxTokenLifetimeSeconds` | integer | The longest accepted `exp - iat` of a platform token, 60 to 90,000 (25 hours), compared with no skew. Null: 3,600. An Azure managed identity needs 86,700 ([Azure managed identity](#azure-managed-identity)). |
| `RequiredClaims` | object | Claim pins ANDed into every rule of this issuer, with the shape and matching of a rule's `Claims`. The Administrator's bound on what Contributors' rules can admit, for example `repository_owner_id` of the company's GitHub organization. |
| `Description` | string | At most 256 characters. |

* A project has at most 20 trusted issuers.
* With `Discovery`, `Issuer` is an absolute `https` URL without query or fragment. With `JwksUri` or `Jwks` it is any string, because it is never fetched.
* Every URL Storyteller fetches (a discovered `Issuer`, a `JwksUri`, and the `jwks_uri` of a discovery document) uses `https` on port 443, a DNS host (no IP literal in any notation, such as `https://2130706433/` or `https://0x7f.1/`) written in ASCII (punycode for international names), and no user info. `MachineAuth:Federation:AllowPrivateNetworks` lifts `https`, the port and the DNS host; user info, non-ASCII hosts and fragments stay refused.
* A discovery document must name exactly `Issuer` as its `issuer`, and its `jwks_uri` must pass the URL rules. Otherwise the issuer is misconfigured: it is logged at `Warning`, its tokens are refused like a rule mismatch, and its discovery is tried again after a minute.
* `PUT` on an existing name may change everything but `Issuer` (`400`, `"The issuer of a trusted issuer cannot change; create a new one."`), because its rules were written for that issuer.
* Creating a name that rules of machines still reference (left behind by a delete) answers `409`, naming up to 10 of those machines, so a re-created name never silently revives rules written for another issuer.
* Deleting a trusted issuer is allowed while rules reference it: it is the kill switch. Those rules stop matching within the 60-second cache of the issuer list.
* Storyteller itself is never a trusted issuer. An `Issuer` equal to `MachineAuth:Federation:Issuer` (case and one trailing `/` ignored) answers `400` `InvalidFederation` with "The issuer … is Storyteller itself; its tokens cannot be exchanged for machine tokens.", and the token endpoint refuses Storyteller tokens as platform tokens, also through an issuer stored before this check. So a user token of the [user token exchange](#user-token-exchange) never becomes a machine token without its actor's restrictions, and a machine token of one project never a machine of another.
* Keys are cached per issuer and its settings, so an edited issuer starts with fresh keys. They are fetched again after `MetadataRefreshMinutes` (60). A token naming an unknown `kid` makes Storyteller fetch again at once when the keys are older than a minute; within that minute, or when the `kid` is still unknown right after the fetch, the exchange answers 503, because the issuer may still be publishing a rotated key. With `Jwks` there is nothing to fetch, and an unknown `kid` is refused. A token without a `kid` is refused with every key source, without a fetch. Concurrent requests share one fetch, and a failed fetch answers the next requests with 503 for 5 seconds.

Storyteller keeps the issuers in the container `organizations`, in the organization's partition `{project}.federation`, one document per issuer with the name as id. The list is cached for 60 seconds per instance and dropped on a write by the same instance.

### Federation rules

| Property | Type | Description |
|---|---|---|
| `Issuer` | string | `Name` of a trusted issuer of the project. |
| `Audience` | string | Required, 1 to 512 characters. The token's `aud` must be this string, or a one-element array holding it. Use the machine's `TokenEndpoint` URL, except for Azure (see [Azure managed identity](#azure-managed-identity)). |
| `Subject` | string | Required, 1 to 512 characters. The token's `sub` exactly, or as a prefix when the value ends with `:*` or `/*`. |
| `Claims` | object | Optional further pins. Key: a top-level claim name (`repository`, `environment`, `repository_owner_id`) or an [RFC 6901](https://www.rfc-editor.org/rfc/rfc6901) JSON pointer for a nested claim (`/kubernetes.io/namespace`). Value: the accepted values. |

A machine has 1 to 10 rules. Create sets them with `MachineAccessCreate.FederationRules`; `PUT …/machines/{id}/federation-rules` replaces them and returns the machine. Rules on a machine of another kind answer `400` (`MachineNotFederated`). Rule changes affect new exchanges only.

```json
PUT v1/acme/billing/access/machines/3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07/federation-rules
[ { "Issuer": "aks-prod", "Audience": "https://api.example.com/api/v1/acme/billing/access/token",
    "Subject": "system:serviceaccount:billing:*", "Claims": { "/kubernetes.io/namespace": [ "billing" ] } },
  { "Issuer": "github", "Audience": "https://api.example.com/api/v1/acme/billing/access/token",
    "Subject": "repo:acme@65/billing@74:environment:production", "Claims": { "repository_id": [ "74" ] } } ]
```

**Matching.** An exchange verifies the platform token against the machine's rules:

1. Only rules whose trusted issuer has exactly the token's `iss` are candidates. Without one the token is refused, and nothing is fetched.
2. The candidates are grouped by trusted issuer, in rule order. Each group verifies the token with **that** issuer's keys and only its rules' audiences:
   * a signature with RS256, RS384, RS512, PS256, PS384, PS512, ES256, ES384 or ES512 (never `none` or HS*), with a `kid` that names one of the keys;
   * `exp` required, `nbf` when present, both with `ClockSkewSeconds`;
   * `iat` present and not in the future, and `exp - iat` at most the issuer's `MaxTokenLifetimeSeconds`, with no skew;
   * `aud` a string or a one-element array: a token minted for several relying parties is refused;
   * `sub` a non-empty string.
3. Each rule of the group is checked again against the current trusted issuer. A rule that an issuer change made unsafe is skipped and logged.
4. A rule matches when the audience, the subject, every key of its `Claims` and every key of the issuer's `RequiredClaims` match. A claim matches when it is a string equal to an accepted value, a number or boolean whose JSON text equals one, or an array with any such element. Objects, null and missing claims never match. The values of a key are alternatives; all keys must match. Comparisons are ordinal and case-sensitive.
5. The first matching rule wins. A rule never matches a token verified by another trusted issuer, even one with the same `Issuer` string, so two clusters with the same issuer string are told apart by their keys.

**Validation.** Create and the rules `PUT` check each rule against its trusted issuer. A failure answers `400` with `ErrorCode` `InvalidFederation` and a message that names the rule and the field, for example `"Rule 2: the audience sts.amazonaws.com belongs to another service."`.

| Field | Rule |
|---|---|
| `Issuer` | Names a trusted issuer of the project. |
| `Audience` | Refused when it belongs to another relying party, so a token minted for that party cannot be replayed here: `sts.amazonaws.com`, `pods.eks.amazonaws.com`, `api://AzureADTokenExchange`, `https://kubernetes.default.svc`, `https://kubernetes.default.svc.cluster.local`; anything starting with `//iam.googleapis.com/`, `https://iam.googleapis.com/`, `https://github.com/` or `https://vercel.com/` (the GitHub and Vercel defaults); the Azure resources `https://management.azure.com`, `https://management.core.windows.net`, `https://graph.microsoft.com`, `https://vault.azure.net`, `https://storage.azure.com`, `https://database.windows.net`; and the trusted issuer's own `Issuer` (the default Kubernetes `--api-audiences`). Case and one trailing `/` are ignored. |
| `Subject` | `*` may appear once, as the last character, right after `:` or `/`: `system:serviceaccount:prod:*`, `repo:acme@65/billing@74:*`, `arn:aws:iam::123456789012:role/ci/*`. |
| `Claims` | At most 10 keys, 1 to 10 values per key, each value 1 to 512 characters. A claim name matches `^[A-Za-z0-9_.:-]{1,128}$`. A pointer is `/` and 1 to 256 characters, with `~1` for `/` and `~0` for `~`; any other `~` sequence is refused. `iss`, `sub`, `aud`, `exp`, `nbf`, `iat` and `jti` cannot be pinned, bare or as `/name`; use `Subject` and `Audience`. `RequiredClaims` follow the same rules. |
| GitHub Actions issuers | Host `token.actions.githubusercontent.com` (any path, so enterprise issuers too) or `token.actions.<subdomain>.ghe.com`, whatever the `KeySource`: the rule or the issuer's `RequiredClaims` must pin `repository_owner_id`, `repository_id` or `enterprise_id`. |
| Vercel issuers | Host `oidc.vercel.com` (global and team issuers): the rule or the issuer's `RequiredClaims` must pin `owner_id`. |
| Google and Entra issuers | `https://accounts.google.com`, `accounts.google.com`, `https://login.microsoftonline.com/…` and `https://sts.windows.net/…`: no subject wildcard. `sub` is the identity's immutable id, so a wildcard would admit every identity of the tenant or of Google. |
| Other issuers | A subject wildcard needs at least one pin in `Claims` or `RequiredClaims`. |

### The token endpoint

`POST v1/{organization}/{project}/access/token` is anonymous: the platform token is the credential. Send the request without `Authorization`: a bearer header is checked before any endpoint runs, and a request with any `Authorization` header is refused with `invalid_request`. The body is `application/x-www-form-urlencoded` (a `charset` parameter is allowed), at most 32 KiB.

| Parameter | Rule |
|---|---|
| `grant_type` | Required: `urn:ietf:params:oauth:grant-type:token-exchange`. Anything else answers `unsupported_grant_type`. |
| `subject_token` | Required: the platform token, a JWT of at most `MaxSubjectTokenBytes` (16 KiB). |
| `subject_token_type` | Required: `urn:ietf:params:oauth:token-type:jwt`, `…:id_token` or `…:access_token` (Azure managed identity tokens are access tokens). The token must be a JWT either way. |
| `client_id` | Required: the machine id. |
| `audience`, `resource` | Optional and repeatable. Every value must equal `MachineAuth:Federation:Audience`, otherwise `invalid_target`. They name the Storyteller token's audience, not the platform token's; leave them out. |
| `scope` | Optional: Storyteller scopes separated by spaces. It must be a subset of the scope strings of the machine's [scopes](#scopes-of-machines) (`invalid_scope` otherwise), and the token gets only that subset, for example `Annotation.Read` for a job that only reads. Without it, the token gets every scope of the machine. A pipeline that needs `Configuration.Transfer` on some runs only can ask for it on those runs and leave it out on the others. |
| `requested_token_type` | Optional: `urn:ietf:params:oauth:token-type:access_token` (default) or `…:jwt`; anything else answers `invalid_request`. `issued_token_type` echoes it. |
| `actor_token`, `actor_token_type` | Not supported (`invalid_request`). |

Any other parameter given twice answers `invalid_request`. A parameter with an empty value counts as absent.

The checks run cheapest first, so the anonymous endpoint reads nothing for unknown projects and untrusted issuers:

1. The request: body size, content type and parameters.
2. The subject token's size, its JWS form and its `iss`, not yet verified.
3. The project's access point must exist, and its policy must enable `Federated`. Nothing of the organization's data is read before this.
4. A trusted issuer of the project must have exactly that `Issuer`; otherwise the machine is not read.
5. The machine must exist with kind `Federated`.
6. The platform token must [match one of its rules](#federation-rules); then `scope` must be a subset of the machine's scopes.
7. A [Storyteller token](#storyteller-tokens) is issued. An exchange writes nothing.

The exchange doesn't look at the [plan](plans.md) of the organization, so this anonymous endpoint says nothing about it. A machine whose 60 days are over still gets its token, and its calls answer `403 FeatureNotInPlan`.

Every failure in steps 2 to 6, except the `scope` subset, answers the same `400 invalid_request` with `"The subject token is not accepted for this machine."`, so unknown projects, unknown machines, disabled kinds and mismatched rules look alike. The reason is logged with the machine id and the trusted issuer name, never with the token: an untrusted issuer at `Debug`, the rest at `Information`. A token that lives too long is logged with its lifetime, such as "the token lives 86700 seconds, longer than 86400": the issuer's `MaxTokenLifetimeSeconds` it needs.

The one exception is the `503` of step 6. It comes when the keys of a `Discovery` or `JwksUri` issuer cannot be fetched, or when the token names a `kid` the issuer has not published (see [Trusted issuers](#trusted-issuers)). Step 6 runs only after steps 3 to 5 have passed and only for the machine's rules of the token's issuer, and the `kid` is looked up only after the token's `aud` has matched the audience of one of those rules. So a `503` tells the caller that the project enables `Federated`, trusts the token's issuer, and has a `Federated` machine with that id and a rule for that issuer; for an unpublished `kid`, also that the rule has the token's audience. The token itself needs no valid signature to learn this. With a `Jwks` issuer, step 6 never answers `503`.

Responses carry `Content-Type: application/json; charset=utf-8`, `Cache-Control: no-store` and `Pragma: no-cache`. Property names are the snake_case names of OAuth, not the API's PascalCase, and errors are OAuth error bodies, not `ErrorResponse`.

```json
200 { "access_token": "eyJ…", "issued_token_type": "urn:ietf:params:oauth:token-type:access_token",
      "token_type": "Bearer", "expires_in": 900, "scope": "Annotation.Read Configuration.Read" }
400 { "error": "invalid_request", "error_description": "The parameter subject_token is missing." }
503 { "error": "temporarily_unavailable", "error_description": "The keys of the trusted issuer could not be retrieved." }
```

| Status | `error` | When |
|---|---|---|
| `400` | `invalid_request` | A malformed request (a missing, repeated or unsupported parameter, a wrong content type, a body over 32 KiB, an `Authorization` header, an actor token), or any refused subject token, as above. |
| `400` | `unsupported_grant_type` | `grant_type` is not the token exchange. |
| `400` | `invalid_target` | An `audience` or `resource` other than `MachineAuth:Federation:Audience`. |
| `400` | `invalid_scope` | `scope` is not a list of scope names separated by single spaces ([RFC 6749 §3.3](https://www.rfc-editor.org/rfc/rfc6749#section-3.3)), checked before the token; or the token matched, but `scope` asks for more than the machine has. A machine without scopes gets it for every exchange. |
| `503` | `temporarily_unavailable` | The keys of the trusted issuer could not be retrieved, the token names a `kid` the issuer has not published yet, or no signing key is available. Only after the project, issuer and machine checks, as above. With `Retry-After: 5`; retry with the same platform token. |

`temporarily_unavailable` on a token endpoint is an extension of [RFC 6749 §5.2](https://www.rfc-editor.org/rfc/rfc6749#section-5.2); clients should key on the 503.

```bash
API=https://api.example.com/api
TOKEN_ENDPOINT=$API/v1/acme/billing/access/token

STORYTELLER_TOKEN=$(curl -sf "$TOKEN_ENDPOINT" \
  -d grant_type=urn:ietf:params:oauth:grant-type:token-exchange \
  -d client_id=3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07 \
  -d subject_token_type=urn:ietf:params:oauth:token-type:jwt \
  --data-urlencode "subject_token=$PLATFORM_TOKEN" \
  -d scope=Annotation.Read | jq -r .access_token)

curl "$API/v1/acme/billing/default/annotations" -H "Authorization: Bearer $STORYTELLER_TOKEN"
```

Reuse the Storyteller token until shortly before `expires_in` runs out, then exchange a fresh platform token. `sform` does this itself for a [pipeline sign-in](#machine-sign-in-for-pipelines).

### Storyteller tokens

A Storyteller token is an [RFC 9068](https://www.rfc-editor.org/rfc/rfc9068) access token signed by Storyteller. There are two kinds, signed with the same key and checked by the same validator: the **machine tokens** of `Federated` machines, described here, and the **user tokens** of the [user token exchange](#user-token-exchange), described in [Storyteller user tokens](#storyteller-user-tokens). A user token has `token_use` `user`; a machine token has no `token_use`. A machine token:

| Part | Value |
|---|---|
| Header | `alg` `RS256`, `kid` of the signing key, `typ` `at+jwt`. |
| `iss` | `MachineAuth:Federation:Issuer`. |
| `aud` | `MachineAuth:Federation:Audience`. |
| `sub`, `client_id` | The machine id. |
| `iat`, `nbf`, `exp` | The time of the exchange, and `TokenLifetimeMinutes` (15) later. |
| `jti` | A GUID. |
| `scope` | The granted Storyteller scopes, separated by spaces. |
| `organization`, `project` | The project of the exchange. |
| `annotation_key` | The machine's `AnnotationKey`, when it has one. |
| `federation_issuer`, `federation_subject` | The trusted issuer name and the platform `sub`, for audit and logs. |

`BearerAuthenticationMiddleware` reads the unverified `iss` first. A Storyteller token goes only to the Storyteller validator, never to the user provider, and `DEV_AUTH` does not skip it. For both kinds the validator requires `typ` `at+jwt` or `application/at+jwt`, RS256, the `kid` of the stored signing key, the exact issuer and audience, and a valid lifetime within `ClockSkewSeconds`; a `token_use` other than `user` is refused. A machine token must carry a string `sub`, `organization`, `project` and `scope`, and no `act`. The API then sees `sub` and `azp` (the machine id), one `roles` claim per scope and `annotationKey`, as for an API key. The access check of every call point-reads the machine instead of only checking that it exists, and requires:

* the token's `organization` and `project` equal to the route's, exactly (ordinal), before the machine is read;
* the machine in the route's project, with the stored kind `Federated`;
* the project still enabling `Federated`.

So a machine token cannot act as an API key machine or outlive its machine, even when it was signed with a stolen key. Any failure is 401 with an empty body. No `WWW-Authenticate` header is sent, as for every other token; only the [step-up](#recent-sign-in-step-up) of users sends one. Each operation then needs its [scopes](#scopes-of-machines) stored on the machine and carried by the token. A scope the token carries but the machine does not store grants nothing, so the token cannot exceed its machine's scopes either, and a token that asked for a subset gets `403 AccessDenied` outside it. A machine token that carries `User.Impersonation` still gets `403` on every route for users only.

The deployment signs both kinds with one RSA 2048 key, stored in the core container, partition `signing-keys`, id `tsk.1`, its `kid` being the RFC 7638 thumbprint, and publishes its public part at [`/api/.well-known/jwks.json`](#discovery-of-the-issuer). With `SigningKeyAutoBootstrap` the first exchange creates it; concurrent instances settle on one key through a create conflict. An instance signs with the stored key for 10 minutes before it reads the store again. If the store then has no key and `SigningKeyAutoBootstrap` is off, or holds a key that is not RS256, the exchange answers 503 instead of signing with the old key, and the next exchange reads the store again. A store that cannot be read keeps the loaded key in use. Validation never creates a key. A validating instance reads the store again after 10 minutes too, and at most once per 30 seconds for an unknown `kid` or while no key is stored; in between, such tokens are refused without I/O.

### Revocation timing

| Change | Takes effect |
|---|---|
| Deleting the machine | At once: every call reads the machine. |
| Disabling `Federated` in the policy | New exchanges at once (they read the access point). Calls with issued tokens within 60 seconds (the policy cache). |
| Deleting or editing a trusted issuer | New exchanges, within the 60-second cache of the issuer list on the other instances. |
| Replacing the rules | New exchanges. |
| [Deleting](access.md#deletion) the project or its organization | New exchanges at once for a deleted project (they read the access point), within 60 seconds for a deleted organization (the cache of the deletion state): `400 invalid_request`, as for a project that does not exist. Calls with issued tokens within 60 seconds (at once on the instance that served the delete): `401`, as for every machine of a deleted target. A restore brings the machines back as fast. |

Machine tokens already issued stay valid until they expire (`TokenLifetimeMinutes` plus `ClockSkewSeconds`), unless the machine is deleted, `Federated` is disabled, or the project or its organization is deleted. There is no revocation list and no replay store. User tokens have [their own rules](#storyteller-user-tokens).

### Configuration

`Program.cs` registers federation with `services.AddFederatedMachineAccess(context.Configuration)` after `AddCertificateMachineAccess`. It works next to the one `ClientCredentials` provider of the deployment. Without it, creating a `Federated` machine answers `501` `MachineAccessNotConfigured` with `"Federated machine access is not configured for this deployment."`. With Cosmos (`AddCosmosDbAnnotations`) the trusted issuers and the signing key are stored as described above; otherwise in-memory stores are used (tests).

The settings live under `MachineAuth:Federation` and are validated at startup:

| Key | Default | Notes |
|---|---|---|
| `Issuer` | `urn:storyteller:{MachineAuth:TrustDomain}` | `iss` of Storyteller tokens, machine and user, and the `issuer` of the [metadata](#discovery-of-the-issuer); RFC 8414 clients need an `https` URL. Changing it rejects the tokens already issued. |
| `Audience` | `urn:storyteller:{MachineAuth:TrustDomain}:api` | `aud` of Storyteller tokens, and the only accepted `audience` or `resource` of both exchanges. |
| `PublicBaseUrl` | none | The public base URL of the API (`https://host/api`), absolute http(s) without query or fragment. `TokenEndpoint`, the URLs of the metadata and the token endpoint a client assertion of the [user token exchange](#actors-and-their-proof) may name are built from it. Without it, from the scheme and host of the request URL, never from `X-Forwarded-Host`, and a client assertion may name only `Issuer`. Set it when the API is reached through another host name, and always for `ClientAssertion` actors, which need it to start. |
| `TokenLifetimeMinutes` | `15` | Lifetime of a machine token, 5 to 60. User tokens follow `Auth:TokenExchange:TokenLifetimeMinutes`. |
| `ClockSkewSeconds` | `30` | Skew for platform, actor and Storyteller tokens, 0 to 120. |
| `MaxSubjectTokenBytes` | `16384` | Larger platform tokens are refused before parsing, and so are larger subject tokens, actor tokens and client assertions of the user token exchange. 1,024 to 32,768. |
| `MetadataRefreshMinutes` | `60` | Age after which discovery documents and key sets are fetched again, 1 to 1,440. |
| `SigningKeyAutoBootstrap` | `true` | Create the signing key on the first exchange when none is stored. When `false` and no key is stored, exchanges answer 503. |
| `AllowPrivateNetworks` | `false` | Lifts the `https`, port 443, DNS host and public address limits of issuer URLs. Development and tests only. |

### Security notes

* **Name-derived issuers and immutable ids.** GitHub organization and repository names and Vercel team and project slugs can be renamed and taken by someone else, and the tokens of every GitHub or Vercel tenant are signed with the same keys. Only the ids tell tenants apart, so rules of these issuers must pin one (see the validation table), best in the issuer's `RequiredClaims`. For Google and Entra, `sub` is the identity's immutable id: pin it exactly. Never identify a Google service account by `email`: a deleted and re-created account keeps its email and gets a new id.
* **Foreign and default audiences.** A rule's audience must be specific to Storyteller. Each platform's default audience (`https://github.com/<owner>`, `https://vercel.com/<team>`, the Kubernetes issuer) goes to every relying party that asks for no audience of its own, and the audiences of AWS, Azure, Google and Kubernetes services belong to them. Rules refuse all of these, so a token handed to another service cannot be replayed here.
* **Multi-audience tokens.** A token whose `aud` lists several relying parties is refused: any of them could replay it.
* **Opaque refusals.** Every refused exchange looks the same to the caller (`400 invalid_request`), so it does not reveal projects, machines, scopes or rules. The `503` of a `Discovery` or `JwksUri` issuer is the exception. A key fetch failure answers `503` only once the project, its policy, the trusted issuer, a `Federated` machine with that id and a rule for that issuer have all matched, and a `kid` the issuer has not published only once the rule's audience has matched too. A caller who knows a machine id can therefore send tokens with a made-up `kid` and no valid signature, and learn whether the project trusts an issuer and which audience a rule uses. Such probes also make Storyteller fetch the issuer's keys again, at most once a minute per trusted issuer. A `Jwks` issuer has no such `503`. Machine ids are not secret: they appear in workflow files as `client_id`.
* **Private networks.** Storyteller fetches discovery documents and key sets from URLs an Administrator enters. The fetch uses no proxy, follows no redirect, times out after 10 seconds (for the whole response, body included) and reads at most 512 KiB. It resolves the host and connects only to an address that the IANA special-purpose address registries mark globally reachable, so no loopback, private, CGNAT (`100.64.0.0/10`), link-local (including `169.254.169.254`), multicast, `fc00::/7` or `fe80::/10` address. IPv4 embedded in IPv6 (mapped, compatible, NAT64, 6to4, Teredo) is checked as IPv4, and other IPv6 addresses must be global unicast (`2000::/3`). It connects to the address it checked, so DNS rebinding cannot redirect it. `AllowPrivateNetworks` lifts all of this; never set it in production.
* **The signing key in Cosmos.** The key is stored unprotected in the core container (the [machine CA](#the-machine-certificate-authority) keeps its key in Key Vault, outside development). Whoever can read that container can mint Storyteller tokens of both kinds. The per-call checks keep machine tokens within existing `Federated` machines of projects that enable the kind, and within those machines' scopes; they cannot act as an API key, certificate or client-credentials machine. User tokens are wider: while the [user token exchange](#user-token-exchange) is on, a minted user token acts for **any existing account**, with that account's roles, through any configured actor. Only the actor's current restrictions, which the API enforces whatever the token says, and the account's existence bound it. Treat read access to the core container like access to every account. **Emergency rotation:** delete the document `tsk.1` (partition `signing-keys`) from the core container. Once each instance's next read of the store succeeds, about 10 minutes later, it stops signing with and accepting the old key, and the next exchange creates a new one (with `SigningKeyAutoBootstrap`; without it, exchanges answer 503 until a new key is stored); restarting the Function App makes it immediate. An instance that cannot read the store keeps the key it has loaded, so during a Cosmos read outage deleting `tsk.1` alone does not revoke the old key. When revocation comes first, restart the Function App right away: until Cosmos recovers, the restarted instances can neither issue nor validate Storyteller tokens. Workloads exchange again after their next 401.
* **Long-lived managed identity tokens.** An Azure managed identity token is cached by the platform for about 24 hours, and its `iat` lies five minutes before the issuance, so its issuer needs `MaxTokenLifetimeSeconds` 86,700, and a leaked token can be exchanged for that long. No issuer takes more than 90,000 (25 hours). There is no replay store: managed identity, Vercel and Kubernetes tokens are reused by design, and single use would break them. Keep the subject exact and the machine's scopes small: give it only the scopes its jobs need, management scopes included, and let the jobs that need fewer leave the others out of `scope`.
* **Secret delivery.** A federated machine with `Secrets.Read` gets the secrets of its project by default, like every machine. A project can give them [only to federated machines](key-values.md#only-these-machines-get-secrets): then a copied API key reads no secret. Limited to machines with a certificate alone, it gives a federated machine none, whatever its scopes. The API decides by the validated token, not by the kind stored on the machine (see also **Secrets in CI** in [Machine sign-in for pipelines](#machine-sign-in-for-pipelines)).
* **Storyteller's own tokens.** Storyteller's issuer cannot be a trusted issuer, and the token endpoint refuses Storyteller tokens as platform tokens, so neither a user token of the exchange nor a machine token of another project becomes a machine token here.
* **Who writes rules.** Contributors create machines of runtime scopes without secrets, so they also write the rules of those federated machines. Creating, resetting or giving new rules to a machine with a `Secrets.*` scope needs `ContributorWithSecrets`, and to one with a management scope `Administrator` (see [Scopes of machines](#scopes-of-machines)), so a Contributor cannot point their tokens at another workload. Administrators bound what all rules can admit with the issuers they trust and their `RequiredClaims`.

### Setting up a platform

Each platform below names the trusted issuer, the rule's audience and subject, the issuer's `MaxTokenLifetimeSeconds`, the `subject_token_type`, and how the workload gets its token. `$AUD` is the rule's audience: the machine's `TokenEndpoint`, for example `https://api.example.com/api/v1/acme/billing/access/token`, everywhere except Azure. The exchange is the [curl request above](#the-token-endpoint).

#### GitHub Actions

* **Issuer:** `https://token.actions.githubusercontent.com`, `Discovery`. An enterprise with a unique issuer (`include_enterprise_slug`) uses `https://token.actions.githubusercontent.com/<enterprise>`; GHE.com uses `https://token.actions.<subdomain>.ghe.com`, optionally with `/<enterprise>`.
* **Audience:** `$AUD`, requested by the workflow. The default `https://github.com/<owner>` is refused.
* **Subject:** `repo:<owner>@<owner-id>/<repo>@<repo-id>:environment:<name>`, `…:ref:refs/heads/<branch>`, `…:pull_request`, or a prefix such as `repo:acme@65/billing@74:*`. Older repositories use the name-based `repo:<owner>/<repo>:…` (see below).
* **Pins:** `repository_owner_id` in the issuer's `RequiredClaims`, `repository_id` in the rule. One of `repository_owner_id`, `repository_id` or `enterprise_id` is required.
* **Lifetime:** the default. A token is valid for a single job, and GitHub's documented example lives 5 minutes.
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:jwt`.

GitHub's immutable subject, `repo:OWNER@OWNER_ID/REPO@REPO_ID:…` (for example `repo:acme@65/billing@74:ref:refs/heads/main`), is the default for repositories created, renamed or transferred after 2026-07-15. Older repositories keep the name-based `repo:OWNER/REPO:…` (`repo:acme/billing:environment:production`) unless the organization or repository opts in, and GitHub Enterprise Server offers only the name-based format. Write the subject in the format the repository uses: a name-based subject stops matching once the repository is renamed or transferred. The id pins exist because a recycled name produces the same name-based `sub`.

The job needs `permissions: id-token: write`. A JavaScript action calls `core.getIDToken('<aud>')`; a shell step asks the runner:

```yaml
permissions:
  id-token: write
  contents: read

jobs:
  sync:
    runs-on: ubuntu-latest
    environment: production
    steps:
      - name: Get a Storyteller token
        env:
          TOKEN_ENDPOINT: https://api.example.com/api/v1/acme/billing/access/token   # also the rule's audience
          MACHINE_ID: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
        run: |
          PLATFORM_TOKEN=$(curl -sf -H "Authorization: bearer $ACTIONS_ID_TOKEN_REQUEST_TOKEN" \
            "$ACTIONS_ID_TOKEN_REQUEST_URL&audience=$(jq -rn --arg a "$TOKEN_ENDPOINT" '$a|@uri')" | jq -r .value)
          STORYTELLER_TOKEN=$(curl -sf "$TOKEN_ENDPOINT" \
            -d grant_type=urn:ietf:params:oauth:grant-type:token-exchange \
            -d client_id=$MACHINE_ID \
            -d subject_token_type=urn:ietf:params:oauth:token-type:jwt \
            --data-urlencode "subject_token=$PLATFORM_TOKEN" | jq -r .access_token)
          echo "::add-mask::$STORYTELLER_TOKEN"
          echo "STORYTELLER_TOKEN=$STORYTELLER_TOKEN" >> "$GITHUB_ENV"
```

This token lives 15 minutes, and nothing renews it. `sform` needs neither step: with `STORYTELLER_ENDPOINT`, `STORYTELLER_PROJECT` (or `STORYTELLER_KEY`) and `STORYTELLER_CLIENT_ID` set, it asks the runner for the token itself and exchanges again as needed (see [Machine sign-in for pipelines](#machine-sign-in-for-pipelines)). So does the configuration provider with `STORYTELLER_ENDPOINT`, `STORYTELLER_KEY` and `STORYTELLER_CLIENT_ID`.

#### Kubernetes

* **Issuer:** the cluster's service account issuer, the `iss` of its tokens.
  * AKS: `oidcIssuerProfile.issuerUrl` (`az aks show -n <cluster> -g <group> --query oidcIssuerProfile.issuerUrl -o tsv`), `https://<region>.oic.prod-aks.azure.com/<tenant>/<id>/`, `Discovery`. Copy it verbatim: it ends with `/`.
  * EKS: `aws eks describe-cluster --name <cluster> --query cluster.identity.oidc.issuer --output text`, `https://oidc.eks.<region>.amazonaws.com/id/<id>`, `Discovery`.
  * GKE: `https://container.googleapis.com/v1/projects/<project>/locations/<location>/clusters/<cluster>`, with its discovery document under that URL. That it can be read without credentials is reported only by third parties; when discovery fails, use `Jwks`.
  * Self-managed: the discovery endpoints of a cluster are not anonymous by default. Use `KeySource` `Jwks` with the output of `kubectl get --raw /openid/v1/jwks`, or `JwksUri` when `--service-account-jwks-uri` points to a public copy. A stored set never refreshes: paste it again after every key rotation of the cluster. Clusters may share an issuer string; give each its own trusted issuer, and their keys tell them apart.
* **Audience:** `$AUD`, in a dedicated projected token. The default token of the `kube-api-access` volume is refused: its audience belongs to the API server. Tokens of AKS workload identity (`api://AzureADTokenExchange`), EKS IRSA (`sts.amazonaws.com`) and EKS Pod Identity (`pods.eks.amazonaws.com`) are refused too; project a separate token for Storyteller next to them.
* **Subject:** `system:serviceaccount:<namespace>:<name>`, or `system:serviceaccount:<namespace>:*` with a pin.
* **Pins:** `/kubernetes.io/namespace`; `/kubernetes.io/serviceaccount/uid` binds the rule to one service account object rather than its name.
* **Lifetime:** the default, which matches the default `expirationSeconds` of 3,600. Raise it to `expirationSeconds` when that is larger (AKS allows up to 24 hours).
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:jwt`.

```yaml
spec:
  serviceAccountName: billing-sync
  containers:
    - name: app
      volumeMounts:
        - name: storyteller-token
          mountPath: /var/run/secrets/storyteller
          readOnly: true
  volumes:
    - name: storyteller-token
      projected:
        sources:
          - serviceAccountToken:
              path: token
              audience: https://api.example.com/api/v1/acme/billing/access/token
              expirationSeconds: 3600
```

The kubelet replaces the token once it is older than 80 % of its lifetime or 24 hours. Read `/var/run/secrets/storyteller/token` again before each exchange; never keep its content. `sform` in the pod does this with `STORYTELLER_TOKEN_FILE=/var/run/secrets/storyteller/token` next to `STORYTELLER_ENDPOINT`, `STORYTELLER_PROJECT` (or `STORYTELLER_KEY`) and `STORYTELLER_CLIENT_ID` (see [Machine sign-in for pipelines](#machine-sign-in-for-pipelines)), and so does the configuration provider with the same variables and `STORYTELLER_KEY`.

#### Vercel

* **Issuer:** the team issuer `https://oidc.vercel.com/<team-slug>`, `Discovery`. A token with a custom audience always carries it, whatever issuer mode the project uses, so the global `https://oidc.vercel.com` never fits. Renaming the team changes the issuer, and `Issuer` cannot change: add a new trusted issuer and move the rules to it.
* **Audience:** `$AUD`. A build gets its token in `VERCEL_OIDC_TOKEN` and a function in the `x-vercel-oidc-token` request header, both with the default audience `https://vercel.com/<team-slug>`, which is refused. `getVercelOidcToken({ audience })` of `@vercel/oidc` 3.7.0 or later exchanges it at Vercel for a token with the rule's audience and the team issuer.
* **Subject:** `owner:<team-slug>:project:<project-name>:environment:<environment>`, where the environment is `development`, `preview`, `production` or a custom environment.
* **Pins:** `owner_id` (`team_…`, required), best in `RequiredClaims`; `project_id` (`prj_…`) in the rule. The slugs in `sub` change when a team or project is renamed; the ids do not.
* **Lifetime:** 7,200. Function tokens live 2 hours (Vercel reuses one for up to 90 minutes) and build tokens 1 hour. 43,200 when development tokens (12 hours) are exchanged too.
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:jwt`.

```ts
import { getVercelOidcToken } from '@vercel/oidc';

const subjectToken = await getVercelOidcToken({ audience: tokenEndpoint });
const response = await fetch(tokenEndpoint, {
  method: 'POST',
  body: new URLSearchParams({
    grant_type: 'urn:ietf:params:oauth:grant-type:token-exchange',
    client_id: machineId,
    subject_token_type: 'urn:ietf:params:oauth:token-type:jwt',
    subject_token: subjectToken,
  }),
});
const { access_token, expires_in } = await response.json();
```

#### Azure managed identity

* **Audience:** the `aud` of tokens for an app registration in your own tenant that stands for Storyteller and nothing else, with the identifier URI `api://<appId>`; the workload asks for `resource=api://<appId>`. The registration's `requestedAccessTokenVersion` decides the token version, whatever endpoint the workload calls: with `2`, `aud` is `<appId>`; with null or `1`, it is `api://<appId>`. A token for an Azure resource (management, Graph, Key Vault, Storage, SQL) is refused.
* **Issuer:** with version 2, `https://login.microsoftonline.com/<tenant-id>/v2.0`; with version 1, `https://sts.windows.net/<tenant-id>/` (with the trailing `/`). `<tenant-id>` is the tenant ID, a GUID (`az account show --query tenantId -o tsv`), never a domain such as `contoso.onmicrosoft.com`: tokens carry the GUID, and discovery under a domain answers with the GUID issuer, which does not equal `Issuer`. `Discovery` works for both versions. A token of the other version is refused.
* **Subject:** the managed identity's object (principal) id; for a managed identity, `sub` equals `oid`. Every identity of the tenant can get a token for the audience, so the subject is the only thing that picks yours, and a wildcard is refused.
* **Lifetime:** 86,700. The managed identity endpoint caches a token per resource for about 24 hours and cannot be made to refresh it, and Entra dates `iat` five minutes before the issuance, so `exp - iat` is 86,700 seconds, and the API compares it with no skew. The managed identity tokens published since 2020 have that lifetime: decoded on Azure VMs, Container Apps Jobs and Container Instances, and reported as 24 hours and 5 minutes on Functions. Microsoft documents the cache of about 24 hours, not the number, and the lifetime is the service's to change: in 2018 and 2019 these tokens lived 8 hours. A longer token is refused, and the API's log names its lifetime ("the token lives 86760 seconds, longer than 86700"): set the maximum to that number, up to 90,000.
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:access_token`.

```bash
# once: the app registration that stands for Storyteller
az ad app create --display-name "Storyteller acme.billing"
az ad app update --id <appId> --identifier-uris api://<appId>
az ad sp create --id <appId>
# then set "requestedAccessTokenVersion": 2 under "api" in its manifest
```

**The rule.** The audience of the machine's rule is the app registration's: `<appId>` with token version 2, `api://<appId>` with 1. It is not the token endpoint, and the server does not change for a managed identity. With token version 2:

```
sform account machine issuer set entra --issuer https://login.microsoftonline.com/<tenant-id>/v2.0 --max-lifetime 86700
sform account machine create --issuer entra --audience <appId> --subject <object id of the managed identity>
```

With token version 1, the issuer is `https://sts.windows.net/<tenant-id>/` and the audience `api://<appId>`.

**The variables.** The workload needs no secret, no file and no script. The C# SDK asks the managed identity for its token before every exchange, so `sform`, the [configuration provider](configuration-provider.md#credentials), [Hosting](hosting.md) and `IStorytellerDocuments` all do. An Azure Function, an App Service or a Container App needs only its app settings:

```text
STORYTELLER_ENDPOINT=https://api.example.com/api
STORYTELLER_KEY=@acme.billing.default.rst.invoicing
STORYTELLER_CLIENT_ID=<machine id>
STORYTELLER_MANAGED_IDENTITY_RESOURCE=api://<appId>
```

* **The resource** is the identifier URI, `api://<appId>`, with either token version: the version changes the `aud` of the token, not the resource the workload asks for.
* **A user-assigned identity:** add `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID=<client id of the identity>`. Without it, the system-assigned identity answers. The subject of the rule is the object (principal) id of the identity that answers, not its client id.
* **The token type:** `STORYTELLER_SUBJECT_TOKEN_TYPE` defaults to `access_token` with a managed identity, so it stays unset.
* **`sform`** takes its project from `-p`, `STORYTELLER_PROJECT` or `STORYTELLER_KEY`, as for every `Federated` machine (see [Machine sign-in for pipelines](#machine-sign-in-for-pipelines)).
* **The host.** App Service, Functions and Container Apps set `IDENTITY_ENDPOINT` and `IDENTITY_HEADER` themselves, and the SDK asks that endpoint. A virtual machine or a scale set has neither, and the SDK asks IMDS. The requests, the rule of `IDENTITY_ENDPOINT` and the failures are in the [SDK readme](../../../src/Platform/Storyteller/Sdk.NSwag/README.md#azure-managed-identity).
* **The cache of the platform.** The SDK asks before every exchange, which a running process makes about every 14 minutes with the default token lifetime. The managed identity endpoint answers with the token it caches for about 24 hours.

A workload without the C# SDK makes the same request itself and exchanges the `access_token` of the answer: `GET {IDENTITY_ENDPOINT}?api-version=2019-08-01&resource=api://<appId>` with the header `X-IDENTITY-HEADER: {IDENTITY_HEADER}` on App Service, Functions and Container Apps, or `GET http://169.254.169.254/metadata/identity/oauth2/token?api-version=2018-02-01&resource=api://<appId>` with the header `Metadata: true` on a virtual machine or a scale set (IMDS). `&client_id=<id>` picks a user-assigned identity.

On AKS, use the [Kubernetes](#kubernetes) path instead of workload identity. Azure Arc, Service Fabric and Cloud Shell have a managed identity protocol of their own: there, the application gets the token in code, see [Federated credentials from code](#federated-credentials-from-code).

#### AWS

* **Issuer:** turn on outbound identity federation for the account once with `aws iam enable-outbound-web-identity-federation`, then read the account's issuer, `https://<id>.tokens.sts.global.api.aws`, from `aws iam get-outbound-web-identity-federation-info`. `Discovery`.
* **Audience:** `$AUD`, as the only audience of the token; a token with several audiences is refused.
* **Subject:** the ARN of the IAM principal, for example `arn:aws:iam::123456789012:role/billing-sync`, or a prefix such as `arn:aws:iam::123456789012:role/ci/*` with a pin.
* **Pins:** the STS claims sit in the object `https://sts.amazonaws.com/`, so their pointers escape the slashes: `/https:~1~1sts.amazonaws.com~1/aws_account`, `/https:~1~1sts.amazonaws.com~1/org_id`, `/https:~1~1sts.amazonaws.com~1/source_region`. Never pin `request_tags`: the caller chooses them.
* **Lifetime:** the default. `DurationSeconds` is 60 to 3,600 (300 when not given).
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:jwt`. Both signing algorithms, `ES384` and `RS256`, are accepted.

```bash
aws sts get-web-identity-token --audience "$AUD" --signing-algorithm ES384 --region eu-central-1 \
  --query WebIdentityToken --output text
```

Call a regional STS endpoint: the global one does not offer the operation. The response is JSON with `WebIdentityToken` and `Expiration`; `--query WebIdentityToken --output text` prints the token alone.

#### Google Cloud

* **Issuer:** `https://accounts.google.com`, `Discovery`.
* **Audience:** `$AUD`.
* **Subject:** the service account's numeric unique id (`gcloud iam service-accounts describe <email> --format='value(uniqueId)'`), never its email. No wildcard.
* **Pins:** with `format=full`, the Compute Engine claims under `google`, for example `/google/compute_engine/project_id`.
* **Lifetime:** the default; the tokens expire within an hour.
* **`subject_token_type`:** `urn:ietf:params:oauth:token-type:id_token`.

```bash
curl -sG -H "Metadata-Flavor: Google" --data-urlencode "audience=$AUD" -d format=full \
  "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/identity"
```

Compute Engine and Cloud Run serve this endpoint, and it returns the token. On GKE, use the [Kubernetes](#kubernetes) path: whether the GKE metadata server serves it to a workload without an IAM service account is not confirmed.

### Federated credentials from code

An application sets the credential of the C# SDK in code with `StorytellerCredential.FromFederatedToken(options)`, for the configuration provider, Hosting and any client. `FederatedTokenOptions` take the machine id (`ClientId`) and exactly one source of the platform token, which the credential asks again before every exchange:

| Source | Use |
|---|---|
| `SubjectTokenPath` | A file that the platform renews, read again and trimmed: a projected Kubernetes token. |
| `AzureManagedIdentity` | The managed identity of an Azure host, as [the variables](#azure-managed-identity) set it. `FederatedTokenOptions.ForAzureManagedIdentity(clientId, resource, managedIdentityClientId)` fills it and sets the token type to `access_token`. Options that set it themselves get `access_token` too, unless they set `SubjectTokenType`; its default is `jwt` for the other sources. |
| `SubjectTokenProvider` | A delegate of the application: any platform. |

No source, or more than one, throws `ArgumentException`: "Set exactly one of SubjectTokenPath, SubjectTokenProvider and AzureManagedIdentity." `FromFederatedTokenFile`, the older name of the factory, takes every source too.

```csharp
options.Credential = StorytellerCredential.FromFederatedToken(
    FederatedTokenOptions.ForAzureManagedIdentity(machineId, $"api://{appId}"));
```

**A provider.** `SubjectTokenProvider` gets a `StorytellerSubjectTokenRequest` and a cancellation token, and returns the platform token.

* **The request** names the `Audience`, the token endpoint as the GitHub runner gets it, and the `ClientId`, the machine id. A provider whose rule names another audience, such as an Azure app registration, ignores the audience.
* **The token** is trimmed. The provider is asked before every exchange, so it decides about its own cache.
* **Failures.** A `StorytellerAuthenticationException` passes as it is. A cancellation that the caller did not request, a `TimeoutException` or an `HttpRequestException` is `Unavailable`, a transient failure for the configuration provider. An empty token, or any other exception, is `Rejected`, a definitive one. The message names the type of the exception, never its message, and the exception is the inner one. A cancellation that the caller requested stays a cancellation.
* **The cache identity.** The credential cannot print a delegate, so two providers of one machine share a [cache identity](configuration-provider.md#the-fingerprint-of-a-credential) of the configuration provider.

With Azure.Identity, for the Azure hosts the built-in source does not cover (Azure Arc, Service Fabric, Cloud Shell). The SDK references no Azure package; the application does:

```csharp
var azure = new DefaultAzureCredential();

options.Credential = StorytellerCredential.FromFederatedToken(new FederatedTokenOptions
{
    ClientId = machineId,
    SubjectTokenType = FederatedTokenOptions.AccessTokenType,
    SubjectTokenProvider = async (request, cancellationToken) =>
        (await azure.GetTokenAsync(new TokenRequestContext([$"api://{appId}/.default"]), cancellationToken)).Token,
});
```

The [SDK readme](../../../src/Platform/Storyteller/Sdk.NSwag/README.md#workload-identity-federation) has the details.

## Caveats and scale of machine access

A deployment has five machine credential kinds. `ClientCredentials` with AuthKit creates one WorkOS Connect M2M application per machine, and every one of those applications sits in the single organization `Auth:AuthKit:MachineOrganizationId`. `ApiKey`, `Certificate` and `CertificateAndApiKey` keep the credential inside Storyteller. `Federated` keeps no credential at all: trust comes from the platforms' issuers, and Storyteller signs its own short-lived tokens. The notes below are how that behaves at a few hundred thousand machines.

### What each call does

A machine call that names a project goes, in a [function open to machines](#functions-open-to-machines) other than the renewal of its certificate, through one of the `CheckAccessTo*Async` checks of `HttpRequestDataExtensions` (the project, one annotation, the annotations of a bulk body, or the project metadata), which share one core. It takes the route's organization and project as they are, requires them to be the ones the credentials were issued for (a client-credentials token names none), and point-reads the `MachineAccessEntity` whose id is the machine id, in that organization's partition `{project}.access` of the container `organizations`. A missing document is rejected with `401`, and the document's `AnnotationKey` decides the [annotation restriction](#annotation-restriction-of-machines), and its `Scopes` the [scopes](#scopes-of-machines) of every operation; for a `Federated` machine the same read also checks the stored kind. Every machine call also reads the project policy (`IMachineAuthenticationPolicyStore`, cached for 60 seconds): an API key or certificate call checks that the machine's own kind is enabled, and a bearer call that its kind (`ClientCredentials` or `Federated`) is enabled.

| Kind | Sent on each call | Work beside the membership read |
|---|---|---|
| `ApiKey` | `Authorization: ApiKey` and the structured `2s.` key | The key carries the organization, project and machine id, and the route must name that project. Storyteller point-reads the same entity and compares a SHA-256 hash. |
| `Certificate` | The client certificate | The chain is built against the configured CA. Revocation checking is off. The thumbprint is then checked against the machine access document (`IClientCertificateStore`). The SAN names the organization and project, and the route must name that project. |
| `CertificateAndApiKey` | The certificate and the API key | Both checks have to succeed, and the organization, project and machine id have to match. With a shared certificate, the certificate has to be a stored, unrevoked shared certificate of the same organization and project, and the machine id comes from the API key. |
| `ClientCredentials` | `Authorization: Bearer` and a JWT | RS256 against the provider's JWKS, which is cached. AuthKit also requires `sub` equal to `client_id`, `aud` equal to `Auth:AuthKit:ClientId`, and `org_id` equal to `MachineOrganizationId`. Scopes come only from `PermissionMap`. |
| `Federated` | `Authorization: Bearer` and a Storyteller token | RS256 against the one Storyteller signing key, held in memory; no user provider is asked. The token's organization and project are checked against the route, exactly, the machine read checks the kind, and each operation checks its scopes against the stored ones. |

The membership read stays a point read as the catalogue grows, as long as the machines are spread across projects. Every machine of one project shares the logical partition `{project}.access`. Cosmos serves a logical partition from one physical partition, and a physical partition is capped at 10,000 RU/s. A point read of this small document is about 1 RU, so one project cannot carry tens of thousands of machine calls per second.

### AuthKit at a few hundred thousand applications

Storyteller never lists WorkOS applications. Create, reset and delete address one application by id, and a live call is allowed by the Cosmos document. API traffic therefore does not grow with the size of the WorkOS catalogue. Provisioning and token issuance do.

WorkOS publishes a general management-API limit of 6,000 requests per 60 seconds per API key ([rate limits](https://workos.com/docs/reference/rate-limits)). `Auth:AuthKit:ApiKey` is that key. The same key also looks up users during account registration. Connect application routes have no separate published limit. WorkOS does not publish a maximum number of M2M applications, or of applications in one organization. It does say an environment can contain any number of organizations.

Create spends two management calls: the application, then the secret. A failed secret deletes the application. Held at 6,000 calls a minute and with the key otherwise idle, 100,000 machines are about 200,000 calls and about 35 minutes, and 500,000 machines are about a million calls and just under three hours. Storyteller retries HTTP 429 up to three times. Any other failure of a POST is left as it is, because repeating a POST can create a second application or a second secret. There is no provisioning queue and no idempotency key. A caller that retries a create which already succeeded gets a second application.

Reset lists the secrets, mints a new one, and revokes the previous ones. At five secrets the oldest is revoked first so the create has room. Two overlapping resets of the same application can revoke the secret the other call has just minted. Delete removes the WorkOS application and then the Cosmos document.

Machines call the token endpoint with their own client id and secret, so those calls do not spend the management key's 6,000 requests. The client-credentials example in the WorkOS token reference expires 300 seconds after it is issued. Storyteller does not choose that lifetime. If tokens in the environment match the example, 100,000 machines refreshing as each token expires send about 330 token requests a second to the AuthKit domain, and 500,000 send about 1,700, before any of them calls Storyteller. Read `expires_in` on a token from the environment before planning that load. Storyteller keeps no revocation list. A token that has already been issued stays valid until `exp`, and the Cosmos membership read still accepts it while the document exists.

`PermissionMap` is copied onto the application at create. A later edit of the map leaves existing applications as they were. Every requested scope needs its own permission, or the create fails before WorkOS is called, so the stored `Scopes` and the permissions of the application are the same set. `AnnotationKey` is stored on the document and is absent from the token; the [annotation restriction](#annotation-restriction-of-machines) is read from the document.

Every application shares one WorkOS organization and one audience, `Auth:AuthKit:ClientId`. `org_id` is that organization for every Storyteller organization and project. The project in the request URL is what the Cosmos read checks, so a token minted for one project fails in another project where that client id has no document. An application created in the WorkOS dashboard, rather than through Storyteller, receives a token that passes the signature checks and then fails the Cosmos read.

When the Cosmos write after a successful create fails, Storyteller asks WorkOS to delete the application. When that delete fails too, the application remains. It can still obtain tokens, and those tokens fail the Cosmos read. Nothing in Storyteller lists WorkOS applications and removes the ones without a document. Those leftovers stay in the one organization.

### Limits shared by every kind

`GET v1/{organization}/{project}/access/machines` reads every machine document of `{project}.access` and returns the whole list in one response. `sform account machine` does the same. A project that holds a large share of a few hundred thousand machines exhausts the function memory and the response. The query has no page size and no continuation token.

The partition `{project}.access` also holds the shared certificates (`scr.{thumbprint}`), the access audit records (`aca.…`) and, in older deployments until their `ttl` removes them, the certificate records (`mcert.{thumbprint}`). The list selects the documents that have an `ObjectId` (`IS_DEFINED(ma.ObjectId)`). Every machine document has one, and none of the other documents does. So the list shows only machines, and a kind of document added to the partition later stays out of it too. The partial document that a failed API key creation can leave behind has an `ObjectId`, so it stays listed and can be deleted (see [access-audit.md](access-audit.md)).

`GET v1/{organization}/{project}/access/machines/{id}` point-reads `{project}.access`, the same partition reset and delete use.

`MachineIds` accepts a GUID, a WorkOS `client_…` id, or a Keycloak client id `42.sform.{organization}.{project}.{32 hex}`. An Entra appId and a federated machine id are GUIDs, so they pass. Organization and project in the Keycloak id are one segment each (`A-Za-z0-9_-`). The ids of the other documents of the partition (`mcert.…`, `scr.…`, `aca.…`) match none of these forms. Get, reset, delete and the federation rules of a machine therefore answer `400` (`Invalid machine id.`) for them. The check runs after the check of the caller's role on the project, which refuses a caller below Contributor first, and before the machine is read.

### The other kinds at the same size

`ApiKey` creates no identity-provider object and uses no token endpoint. Create generates a secret, stores its hash, and upserts one Cosmos document. Reset patches the hash, under the document's ETag, and reads the record back; the masked key (`2s.***`) does not change, so nothing is written after the hash, and the reset never writes the whole document. Each call parses the key and compares the hash. The secret stays valid until reset, so it travels on every call, and a leaked key works until then. This is the kind that can reach a few hundred thousand machines on Cosmos throughput alone. The list and the get-by-id behaviour above still apply, and one busy project is still one hot partition.

`Certificate` issues a PKCS#12 from Storyteller's CA and stores the thumbprint, the lifetime and the expiry on `MachineAccessEntity`. That entity is the only document that decides a machine's certificate: create and renewal write it, delete removes it, and authentication reads it through `IClientCertificateStore` (`CosmosClientCertificateStore`, registered by `AddCosmosDbAnnotations`), by the machine id in the certificate. It accepts the current thumbprint until the certificate expires, and the previous one until `PreviousValidUntil`. The read is one point read per call with a certificate and is not cached, so a renewal and a delete count on every Functions instance as soon as its read sees the write. On the instance that wrote, that is the next read. The account uses Session consistency, which promises no limit to the other instances: a replica that lags can still show them the old document for a moment, and then a new certificate gets `401` (retry) or that of a deleted machine still works. Older deployments kept a second document per certificate (id `mcert.{thumbprint}`), which a renewal never wrote, so a renewed certificate was refused; nothing reads or writes these documents any more, and their `ttl` removes them 30 days after the certificate expires. The hot partition is still one busy project. Chain building runs on every call. Shared certificates use a separate Cosmos store (`CosmosSharedCertificateStore`). Validating one is a point read of its document (`scr.{thumbprint}` in the project partition): a certificate the project never issued is refused even when Storyteller's CA signed it, and so is a revoked one. Lookups are cached in the process, hits for 5 minutes and misses for 30 seconds; the admin list is cached per project for 5 minutes (30 seconds when empty). Issuing or revoking evicts both on the instance that made the change, so other instances see a revoked shared certificate within 5 minutes.

`CertificateAndApiKey` does both. Both halves are durable in Cosmos, so the pair works on every instance.

`Federated` creates nothing outside Storyteller. Create checks the rules against the project's trusted issuers (cached) and upserts one Cosmos document. A call costs what an API key call costs: a signature check in memory and the point read of the machine. The work moves to the exchange, once per Storyteller token: a point read of the access point in the core container, the cached issuer list, a point read of the machine, the issuer's keys (cached per issuer, fetched again after `MetadataRefreshMinutes`, one fetch shared by concurrent requests), the signature and rule checks, and one RSA signature. An exchange writes nothing. A workload that keeps its token until it expires exchanges about four times an hour with the default 15 minutes, so 100,000 such machines make about 110 exchanges a second and 500,000 about 560. Storyteller sends the platforms nothing but key fetches; workloads get their platform tokens themselves. The signing key is one Cosmos document, read every 10 minutes per instance, and at most once per 30 seconds more for tokens with an unknown `kid`.

The thumbprint of a validated certificate is kept in the invocation (`PresentingCertificateThumbprint`), and the [key/value secret delivery](key-values.md#only-these-machines-get-secrets) uses it: a project that gives its secrets only to machines with a certificate hands them to a machine only when the call presented one, whatever scopes its token or API key carries. A federated machine never presents one.

Entra ID and Keycloak `ClientCredentials` follow the same Storyteller shape as AuthKit: one external object per machine, a JWT checked locally, and the Cosmos document as the allow list. Entra provisioning is Microsoft Graph (application, service principal, and one app-role assignment per scope, so up to 11 assignments per machine) in one tenant, so the tenant's directory-object quota and Graph throttling are the figures to confirm before a large rollout. Keycloak provisioning is the admin API of one realm; how many clients that realm can hold is a property of that Keycloak deployment.

## 401 and 403

The two status codes mean different things, so a client knows whether signing in again can help:

| Status | Meaning | Body |
| --- | --- | --- |
| `401` | The credentials are missing, invalid or expired, or a user token does not carry `User.Impersonation` (Debug builds skip this check). | none |
| `401` | A user token that the provider's validator refuses under the Storyteller rules: an Entra ID token without a GUID `tid` and `oid` (see [Account ids](#account-ids)), a Keycloak token of a client outside `Auth:Keycloak:AllowedClientIds` (see [How Keycloak tokens are checked](#how-keycloak-tokens-are-checked)), or an AuthKit user token with `act`, the token of a WorkOS impersonation (see [How AuthKit tokens are checked](#how-authkit-tokens-are-checked); Debug builds do not check it). | none |
| `401` | A provider token issued to an actor of the user token exchange: its `aud` is one of an actor's `SubjectAudiences`. This applies in every build, even when its provider accepts the token (see [Storyteller user tokens](#storyteller-user-tokens)). | none |
| `401` | Machine credentials that fail their checks: a machine the project does not know or whose kind it does not enable, an API key or a certificate whose record has no scopes, a Storyteller machine token whose machine is gone or no longer `Federated`, or an API key, a certificate or a Storyteller machine token whose project is not exactly the route's. A machine whose project or organization is [deleted](access.md#deletion), whatever its scopes, also for its certificate renewal; its federated token exchange answers `400 invalid_request` as for a project that does not exist (a deleted view gives the machine `404 ViewDeleted` for that view only). | none |
| `401` | A [Storyteller user token](#storyteller-user-tokens) whose account is gone, whose actor is no longer configured, whose client app is in `Auth:TokenExchange:DeniedClientIds`, or which names an unknown restriction or a `subject_client_id` that is not a client id, and every Storyteller user token while the exchange is off. | none |
| `401` | A user whose sign-in is older than `Auth:StepUp:MaxAge` called an operation that needs a [recent sign-in](#recent-sign-in-step-up): secret values, roles and members, machine credentials, allowing a client app to write. "This operation needs a recent sign-in: sign in again, then repeat it. A sign-in counts for 10 minutes." Signing in again helps; a refresh of the token does not. | `ErrorResponse` with `ErrorCode` `StepUpRequired` and `Details.MaxAge` in seconds, and the header `WWW-Authenticate: Bearer error="insufficient_user_authentication", error_description="A recent sign-in is required", max_age="600"` |
| `403` | The user is authenticated, but their account role on the organization or project is too low for the operation. Signing in again does not help. A user (or a delegated token of the user) gets this on every route of an organization they are not a member of; a machine gets `401` there on the routes it may call, because its project is not the route's, and `403` on the routes for users only. A route whose organization or project is not a name (a case variant, a dot) gets `400 InvalidName` from everybody, before the credentials are checked ([Names in routes](access.md#names)). | `ErrorResponse` with `ErrorCode` `AccessDenied` |
| `403` | The user acts through an actor whose [restrictions](#restrictions-of-actors) forbid the operation, in any build; the role check comes first. "The token acts for the person through an actor that may not reveal secrets.", or "… that may not give the secrets of the project to more machines. The person can make this change themselves." Accepting the [agreements](access.md#agreements) (`POST v1/access/account/agreements`) through any actor, whatever its restrictions: "Only the person accepts the agreements, not a client that acts for them." Also any actor on a delete, restore or purge of an organization, a project or a view, and on the routes that decide about a [write consent](access.md#write-consents), before the role check. | `ErrorResponse` with `ErrorCode` `ActorRestricted` |
| `403` | The user acts through an actor with a client app that may only read (`ReadOnly`), and the request is not a `GET`, `HEAD` or `OPTIONS` nor one of the operations that only read, in any build; it comes before the role checks. "The token acts for the person through a client app that may only read; the change is refused." | `ErrorResponse` with `ErrorCode` `ActorReadOnly` |
| `403` | The user acts through an actor with a client app that may only read until the user allows it to write (`ReadOnlyWithoutConsent`), and no [write consent](access.md#write-consents) of the user covers the change; before the role checks. The limits inside an allowed write (a secret pair, a new binding except `@public(key)`) come after them ([What a write consent allows](access.md#what-a-write-consent-allows)). "The token acts for the person through a client app that may only read in the project 'acme.web' until the person allows it to write there; the change is refused.", or "No write consent of the person covers this change: …" for a change that no consent allows. | `ErrorResponse` with `ErrorCode` `WriteConsentRequired` or `WriteConsentNotEnough` |
| `403` | A machine called a function that is not open to machines, or a mode for users only of one that is, in any build and whatever its credentials carry. A closed function refuses before it runs, so before the request body is read: "Only users may call this operation; machines cannot.", or the route's own message (see [Functions open to machines](#functions-open-to-machines)). | `ErrorResponse` with `ErrorCode` `AccessDenied` |
| `403` | A machine restricted to an annotation addressed another annotation, or an operation of the whole project (see [Annotation restriction of machines](#annotation-restriction-of-machines)). | `ErrorResponse` with `ErrorCode` `AnnotationRestricted` |
| `403` | A machine called an operation without one of its scopes: the machine was not created with it ("This operation needs the scope Schema.Write, which the machine was not created with."), or its credentials do not carry it ("…, which the credentials of the machine do not carry."). See [Scopes of machines](#scopes-of-machines). | `ErrorResponse` with `ErrorCode` `AccessDenied` |
| `403` | A machine with the scope for secrets asked for a secret, and its project gives its secrets only to other kinds of machines (see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)). | `ErrorResponse` with `ErrorCode` `MtlsRequired` or `FederationRequired` |
| `403` | A machine whose kind needs a feature that the organization's [plan](plans.md) doesn't include any more, after its [60 days](plans.md#the-60-days): "The plan of the organization 'acme' doesn't include federated machines (FederatedMachines) any more, and its existing machines worked until 2027-04-02 00:00 UTC." Its credentials are right, so new ones don't help. | `ErrorResponse` with `ErrorCode` `FeatureNotInPlan` |

Only the step-up `401` has a body and a `WWW-Authenticate` header, because it is the one case where signing in again helps a valid token. Every other `401` has neither, so it never says why a credential failed; the API logs the reason.

**Scopes describe machines, roles describe people.** A user role check runs on every project endpoint (`CheckAccessToProjectAsync`, `CheckAccessToAnnotationAsync`, `CheckAccessToAnnotationsAsync` and `CheckAccessToProjectMetadataAsync`) and inside the access-management operations. Users need no data scope there, only `User.Impersonation`. Reads need `Reader`. Writes to annotations, configurations, templates, schemas and machines need `Contributor`, and so do reading the machine authentication policy, reading trusted issuers and replacing federation rules. Secret values and secret writes need `ContributorWithSecrets`, and so do creating a machine with a secrets scope, resetting one, replacing its federation rules and deleting it. Shared certificates, access points, setting the machine authentication policy, changing the project settings and writing trusted issuers need `Administrator`, and so do creating a machine with a management scope, resetting one, replacing its federation rules and deleting it, and the export and the import of a view, with the reads of their jobs ([export-import.md](export-import.md#access)). Granting or revoking `Owner` needs `Owner`.

Machines have no role. They may call only the [functions open to machines](#functions-open-to-machines), and each operation of a project among them, except the renewal of a certificate, needs its [scopes](#scopes-of-machines): a read its read scope, a write its write scope, and a bulk or structural operation also its management scope. That is `Configuration.Transfer` for the export and import of a view (with the read scopes of the included kinds, or the scopes of their direct writes) or of key/values, `Schema.Write` for schema writes and the import of schemas, `Template.Write` for template writes and the import of templates, `Annotation.Manage` for the bulk create, soft delete and restore of annotations and their import, and `KeyValue.Manage` for the protect and bulk restore of key/values. Debug builds (`DEV_AUTH`), which start only in `Development` and outside the hosting platforms, skip the `User.Impersonation` check and the project role check of users. The checks of machines (the functions open to them, their document, the credential policy, the annotation restriction and the scopes) and the restrictions of actors run in every build.

Other access-management errors use the same `ErrorResponse` shape, without exception details:

| Status | `ErrorCode` | When |
| --- | --- | --- |
| `400` | none | Grant or revoke with a missing account, a missing access point key, or the role `None`. |
| `400` | none | An empty body or `null` where an account, an access point, a machine, a permission, a machine authentication policy or a shared certificate is required: `The account is missing.`, `The permission is missing.` and so on. |
| `400` | none | An account, access point, project update, machine, permission, machine authentication policy or shared certificate body that does not fit its type: invalid JSON, another shape, or a required member left out. The message names the expected body and the JSON path, for example `The request body is not a shared certificate (at $).` |
| `400` | none | A machine with a scope that does not exist or a list of scopes without a runtime scope. |
| `400` | `MachineAccessNotSupported` | A machine of a kind the project does not enable, a machine without a kind for a project whose every kind the deployment turned off, a shared certificate on a machine of another kind than `CertificateAndApiKey`, a reset of a `Federated` or a `Certificate` machine, or a shared certificate of a project that does not enable `CertificateAndApiKey`. |
| `400` | `InvalidFederation` | A trusted issuer or a federation rule fails [validation](#federation-rules), a `PUT` changes the `Issuer` of a trusted issuer, or the body of a federation `PUT` is not a trusted issuer or a list of federation rules. |
| `400` | `MachineNotFederated` | Federation rules for a machine of another kind. |
| `400` | `NotInRenewalWindow` | A certificate renewal before its window opens (see [The `MachineAccess` object](#the-machineaccess-object)); the message names when it opens. |
| `400` | `SignUpIncomplete` | Creating an account (also by joining the exhibition) in a deployment that asks for the agreements without `SignedUpAs` (`Business` or `Consumer`) or without `AgeConfirmed: true`, or accepting them with a `SignedUpAs` that is neither (see [Agreements](access.md#agreements)). |
| `401` | `StepUpRequired` | A grant, a revoke, a member's role change or removal, an invitation, a new or reset machine, new federation rules, a replaced trusted issuer, a shared certificate, allowing a [write consent](access.md#write-consents), or a delete, restore or purge of an organization, a project or a view by a user whose sign-in is not [recent](#recent-sign-in-step-up), with `Details.MaxAge` and `WWW-Authenticate`. |
| `403` | `ActorRestricted` | Through an actor under `NoSecretReveal`, an operation that gives out credentials that read secrets, or a machine authentication policy that enables a kind when machines the project already has would then get its secrets; through any actor, a delete, restore or purge of an organization, a project or a view (see [Restrictions of actors](#restrictions-of-actors)); through any actor, accepting the [agreements](access.md#agreements), changing the [type of an organization](access.md#the-type-of-an-organization), or deciding about a [write consent](access.md#write-consents). |
| `403` | `ActorReadOnly` | Through an actor under `ReadOnly`, every change of access: grants, members, invitations, machines, policies, issuers and certificates (see [Restrictions of actors](#restrictions-of-actors)); the lifecycle of organizations, projects and views answers `ActorRestricted`. |
| `403` | `WriteConsentNotEnough` | Through an actor under `ReadOnlyWithoutConsent`, the same changes of access: no [write consent](access.md#what-a-write-consent-allows) covers them. |
| `404` | `NotFound` | The target account, the access point or the machine access does not exist, the machine was deleted during its reset, or it has no API key to reset (it is being deleted, or its creation failed). A certificate renewal with a certificate that signs in but is not the machine's own, or of a machine without the expiry of its certificate. `GET` and `DELETE` of a machine or a trusted issuer that does not exist answer `404` without a body. |
| `409` | `AccountExists`, `AccessPointExists` | The account or project already exists. |
| `409` | `AgreementVersionsOutdated` | Creating an account (also by joining the exhibition) or accepting the agreements with versions that are missing or not the current ones: both for a business, the CLA for a private person (see [Agreements](access.md#agreements)). |
| `409` | `BusinessToConsumerRefused` | Accepting the agreements as a private person for an account that is a business customer, or that accepted nothing yet (see [Agreements](access.md#agreements)). |
| `409` | `FeatureNotOffered` | A new or reset machine, a shared certificate, or a policy that enables a kind, for a kind that the deployment [turned off](#machine-authentication-policy). |
| `409` | `FeatureNotInPlan` | A new machine, a shared certificate, or a policy that enables a kind, for a kind that the [plan](plans.md) of the organization doesn't include. |
| `409` | `FederatedIssuerInUse` | Creating a trusted issuer whose name rules of machines still reference. |
| `409` | `ElevatedRole` | Revoke names a lower role than the member holds. Revoke the stored role instead. |
| `409` | `LastOwner` | The revoke would leave the access point without an `Owner`. |
| `409` | `Conflict` | A reset of a machine whose API key another reset replaced meanwhile, a reset of a machine that changed three times in a row while it wrote, a renewal of its certificate during which it did the same, a federation rules `PUT` of one that changed twice, a trusted issuer `PUT` that another request created or deleted after this one read it (the create never replaces it, the replace never creates it again), or a machine authentication policy `PUT` of a project that changed twice, or, through an actor under `NoSecretReveal`, of a policy that changed after it was checked, or whose project gives its secrets to other machines since then. Reload and retry: the retry runs the checks of a create or a replace again. |
| `413` | `BodyTooLarge` | A body larger than its route reads: 8 KiB for an account, an access point, a project update, a permission, a machine authentication policy or a shared certificate, 16 KiB for the [project settings](access.md#project-settings), 1 MiB for a trusted issuer, and 4 MiB for a machine or its federation rules. |
| `501` | `MachineAccessNotConfigured` | The deployment lacks what a machine operation needs: the `ClientCredentials` provider (create, reset, delete), the federated provider (create, reset of a `Federated` machine), the AuthKit machine organization, the AuthKit permission or Entra ID app role of a requested scope, or the service principal of the API application in the Entra ID machine tenant. The deployment has to be configured; the request is not at fault. |

Grant only raises a role. To lower one, revoke the current role and grant the new one, or set the exact role through the members endpoint. Members, invitations, the type of an organization, the write consents, the description and the settings of a project, and the deletion of organizations, projects and views (`OrganizationDeleted`, `ProjectDeleted`, `ViewDeleted`, `ConfirmationRequired`, `DeletionInProgress`, `TargetNotDeleted`, `ExhibitionInUse`, `DefaultViewProtected`), with their own error codes, are described in [Access points](access.md).

The token endpoints of federated machines and of the user token exchange are anonymous and answer OAuth errors (`400` and `503`) instead of `ErrorResponse`; see [The token endpoint](#the-token-endpoint) and [The user token endpoint](#the-user-token-endpoint).

## CORS for browser clients

Browser clients, such as the admin UI, call the API from another origin. The deployed Function App's CORS settings must allow the origin of each such client (for example `https://admin.42for.net`). The clients send bearer tokens in the `Authorization` header and no cookies, so `Access-Control-Allow-Credentials` stays off and no cookie settings are needed. The anonymous `GET v1/auth/configuration` must be reachable from the same origins, because clients read it before they sign in, and so must the internal `GET internal/v1/clients/configuration`, whose request header `X-2S-Client-Key` the preflight must allow ([the clients](own-configuration.md#the-clients)); without it the admin UI works with its own settings. Local development keeps `"CORS": "*"` in `local.settings.json`.

```bash
az functionapp cors add --name <function-app> --resource-group <group> --allowed-origins https://admin.42for.net
```

[Conditional writes of annotations](annotation-lifecycle.md#versions-and-conditional-writes) need more from a browser on another origin:

* The preflight must allow the request headers `If-Match` and `If-None-Match`, as it allows `Authorization` and `Content-Type`. A proxy or API Management with its own CORS policy has to list them.
* Script reads the `ETag` of a cross-origin response only when `Access-Control-Expose-Headers` names it. The Function App's CORS settings hold the allowed origins and credentials only, so they cannot expose a response header: a cross-origin browser gets no tag to send back. A same-origin proxy avoids CORS altogether, and API Management in front of the API can add `ETag` to `Access-Control-Expose-Headers`.
* A [merge `PATCH`](annotation-lifecycle.md#merge-writes-patch) without a condition needs no `ETag`. The preflight has to allow only the method `PATCH` and its `Content-Type` (`application/merge-patch+json` or `application/json-patch+json`), so a cross-origin client can change single members of an annotation without losing concurrent changes of the others.

The admin UI uses the `PATCH` without a condition for annotations: it writes every change of an existing annotation as a merge patch or a JSON Patch of only that change (a `test` operation in the body, not `If-Match`, guards its label edits), so its annotation writes need only `PATCH` and the two patch media types in the preflight, and send neither `If-Match` nor `If-None-Match`. Its saves of the project settings do send `If-Match` (below).

For the same reason a cross-origin browser reads neither `WWW-Authenticate` nor `X-2S-Secrets-Withheld`. The [step-up](#recent-sign-in-step-up) repeats its window in the body, and the admin UI tells a stale sign-in by the `auth_time` of its own token.

The [project settings](access.md#project-settings) need no `ETag` header for a conditional write: their tag is their `Version` in quotes, and the body of every read and write carries the `Version`. A cross-origin browser builds `If-Match: "7"` from it. The preflight must allow the request header `If-Match` and the methods `PUT` and `PATCH`, with the `Content-Type` `application/merge-patch+json` of a merge patch.

## Switching an existing deployment

`Account.Id` is the [account id of the provider](#account-ids): `{tid}:{oid}` under Entra ID, the WorkOS user ID under AuthKit, and the realm's `sub` under Keycloak. They are unrelated, so **changing `Auth:Provider` on a deployment that already has accounts orphans them**. Access maps, ownership and the [audit actors](audit-stamps.md#the-actor) (`Account` with the account id as its id) on annotations, configurations and key/value pairs stop resolving. AuthKit can federate to Microsoft sign-in, but the id still changes. Under Entra ID the host notes the rule once at start ("Entra ID accounts are keyed by {tid}:{oid} of the user token. Accounts registered under another identity provider, or under the pairwise Entra sub, do not resolve."), so the reason shows in the logs. The Entra ID account id changes in this version as well: accounts were keyed by the pairwise `sub` before and are keyed by `{tid}:{oid}` now, so an Entra ID deployment that already has accounts orphans them on upgrade, even without a change of `Auth:Provider`. Nothing migrates them. Each person registers again (`POST v1/access/account`) and is given their roles again, and DbCreator, run again with `baseAccount:id` set to the owner's `{tid}:{oid}`, seeds the owner of its organization again; it merges the owner into the access maps of that organization and its default project and keeps the members already there, so orphaned members have to be removed by hand. No deployment had Entra ID accounts when the id changed. A deployment has one provider at a time, and accounts are not linked across providers. A migration tool is not available yet.

## Not available yet

* User tokens issued by the AuthKit domain (Swagger UI and MCP sign-in) are not accepted as bearer tokens alongside device-flow tokens. The [user token exchange](#user-token-exchange) accepts them through `Auth:TokenExchange:AdditionalIssuers`, and M2M tokens from the AuthKit domain are accepted. See [OpenAPI and Swagger UI](#openapi-and-swagger-ui).
* One deployment has one user identity provider, and accounts are not linked between providers.
* `sform` cannot sign in under Keycloak (the API side is in place), and the admin UI signs in through AuthKit only. A Keycloak user registers with `POST v1/access/account` (see [Registering a Keycloak user](#registering-a-keycloak-user)).
* The user token exchange issues no refresh tokens, exchanges no token that already names an actor (no chained actors), and has no actors per project. Storyteller offers no dynamic client registration of its own.
* A combination of an mTLS certificate and client credentials (`CertificateAndClientCredentials`) is not available.
* The scopes of an existing machine cannot be edited. Create a new machine and delete the old one (see [Scopes of machines](#scopes-of-machines)).
* The Storyteller signing key cannot be rotated except by the [emergency procedure](#security-notes), and it cannot live in Key Vault. So the [JWKS](#discovery-of-the-issuer) publishes one key and never a next one.
* The token endpoint of federated machines has no replay protection and no rate limit. Rules know only exact values and a separator-anchored subject prefix; there are no glob, regex or CEL conditions. The replay limit of the user token exchange and its record of client assertions are kept in memory per instance.
* Only the [step-up](#recent-sign-in-step-up) `401` carries a `WWW-Authenticate` header. The other `401` responses carry none, so a client gets no `invalid_token` challenge.
* The step-up checks the time of a sign-in, never its method: the API cannot prove MFA (see [MFA policy](#mfa-policy)). `sform` cannot ask for a fresh sign-in, MCP clients cannot send `max_age`, and Entra ID's authentication contexts (claims challenges) are not used. The key/value policy and the machine authentication policy need no recent sign-in (an accepted risk, see [Limits of the step-up](#limits-of-the-step-up)).
