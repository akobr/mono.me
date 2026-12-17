# Raise the Bound of a Trusted Issuer's Token Lifetime for Azure Managed Identities

Linear: [424-419](https://linear.app/424fun/issue/424-419/raise-the-apis-bound-for-a-federated-tokens-lifetime-so-azure-managed), found in the review of the exhibition playground (424-361, PR #236, findings SEC-1 and DEP-1).

Line numbers refer to the tree this plan was written against (`bff15c3b4`). No application code is changed by this document. Before it was written, five independent readers mapped the public evidence of a managed identity token's lifetime, the API and the CLI, the admin UI with its automation tests, the documentation with the exhibition's runbook, and the MCP server's actor token. CodeRabbit's coding plan on the issue was read as a second opinion. Their findings are in Current State.

## Problem

A machine that federates with an **Azure managed identity** is refused by the API.

- The API accepts a platform token only when its `exp - iat` is at most the trusted issuer's `MaxTokenLifetimeSeconds`, with no skew.
- That setting takes at most 86,400 seconds (24 hours).
- A managed identity token lives 86,700 seconds: Entra issues it for 24 hours and dates `iat` five minutes before the issuance.

So even an issuer set to the maximum refuses every managed identity token, with the reason `the token lives longer than 86400 seconds`. No setting fixes it, and `authentication.md` recommends the value that fails. This blocks the go-live of the exhibition playground: its five machines are federated with managed identities and have no other credential, and its runbook stops at step 7 until the bound is raised.

The MCP server's actor token has a related edge. Its age, not its lifetime, is checked, against at most 1,440 minutes. A managed identity token reaches that age five minutes before its `exp`, and the platform's identity endpoint may still hand it out then.

## Current State

### The lifetime of a managed identity token

No token of this platform's identities was decoded: the exhibition's images are chiseled and have no shell, and the MCP server's container has no tool to call the identity endpoint. The public evidence is consistent:

- Every decoded managed identity token that was found has `exp - iat = exp - nbf = 86,700`, with `iat = nbf`:
  - Azure VMs through IMDS, system- and user-assigned identities, v1 tokens: an Azure CLI contributor's decoded tokens (`Azure/azure-cli#13188`, 2020) and IMDS answers (`#19396`, 2021: `expires_on - not_before = 86,700`); a confidential VM (2023); Azure ML compute on IMDS api-version `2021-12-13` (Tenable TRA-2025-02, 2024).
  - Functions (the `IDENTITY_ENDPOINT` of api-version `2019-08-01`): "a lifetime of 24 hours and 5 minutes" (`Azure/azure-sdk-for-net#27019`, 2022, not disputed by the SDK team).
  - Container Apps Jobs (2026) and Container Instances (December 2026): 86,700 seconds between `iat` and `exp`, a token for a custom app registration's audience in the first.
- Microsoft's own sample tokens (the access tokens page, v1 and v2) and an IMDS sample of a 1-hour token have `exp - iat = 3,900`: the same five minutes on `iat`. Microsoft documents that the back end caches a token per resource for about 24 hours, that a refresh cannot be forced, and that the lifetime of a managed identity token cannot be configured. It does not state 86,700.
- The lifetime is the service's and has changed before: in 2018 and 2019 these tokens lived 8 hours (`exp - nbf = 29,100`).
- The App Service and Container Apps endpoints answer only `expires_on`; `iat` is visible only in the token. `expires_in` of IMDS is the time left when the token is served, not its lifetime.
- The endpoint returns its cached token, also minutes before its `exp` (a Container Apps report in `Azure/azure-sdk-for-rust#5813`: a request six minutes before the expiry got the same token back).

### The API

- `FederationValidation.MaxTokenLifetimeSeconds = 86400`, with `MinTokenLifetimeSeconds = 60` and `DefaultMaxTokenLifetimeSeconds = 3600` (`Backend.Core/src/Accessing/Federation/FederationValidation.cs:23-26`). `ValidateIssuer` refuses a value outside the range with "The maximum token lifetime must be between 60 and 86400 seconds.", built from the constants (lines 114-118). `FederationHttp.PutFederatedIssuer` calls it (`Api.Functions/src/V1/FederationHttp.cs:169`).
- `SubjectTokenVerifier` passes `issuer.MaxTokenLifetimeSeconds ?? DefaultMaxTokenLifetimeSeconds` as the policy's `MaxLifetimeSeconds` (`Access.Federation/src/SubjectTokenVerifier.cs:145-151`) and logs a refusal's reason with the machine id and the issuer's name, never the token (lines 156, 211-217).
- `IssuerTokenVerifier.CheckPolicy` compares `exp - iat` with the maximum without skew and refuses with `the token lives longer than {maxLifetime} seconds` (`Access.Federation/src/IssuerTokenVerifier.cs:171-182`). The reason does not name the token's lifetime, so a refusal tells an operator nothing about the token. The class comment says a machine's platform token "lives at most an hour" (lines 8-11).
- The model's comment says "Range 60..86400" (`Abstractions.Access/src/Model/FederatedIssuer.cs:24`). The OpenAPI documents of both SDKs declare the member as a nullable `int32` with no description or maximum, so the comment reaches no generated code.
- Tests: `FederationValidationTests` accepts null, 60, 3,600 and 86,400 and refuses 0, 59 and 86,401 with the message (`Backend.Core/test/FederationValidationTests.cs:270-288`). `SubjectTokenVerifierTests.TokenLongerThanTheIssuersLimit_IsRefused` covers a 2-hour token (`Access.Federation/test/SubjectTokenVerifierTests.cs:269-278`). `FederationHttpTests` has no lifetime case. `RequestBodyLimitsTests` uses the constant; 90,000 has as many digits as 86,400.

### The CLI

- `sform account machine issuer set --max-lifetime` says "60 to 86400. Default: 3600." (`Cli/src/Commands/MachineAccess/MachineIssuerSetCommand.cs:51`). The CLI forwards the value and has no range of its own. No test or snapshot pins the text; the coverage checks of `Cli.AutomationTests` check option names only.

### The MCP server's actor token

- An actor's workload identity token is checked by its age: `now - iat > MaxActorTokenAgeMinutes * 60 + ClockSkewSeconds` is refused with `the token was issued more than {maxAge} seconds ago` (`IssuerTokenVerifier.cs:166-170`, `ActorAuthenticator.cs:198-204`). Its lifetime is not limited.
- `MaxActorTokenAgeMinutes` defaults to `MaxActorTokenAgeMinutesLimit = 1440`, and the validator takes 5 to 1,440 (`Backend.Core/src/Accessing/TokenExchangeOptions.cs:13-14, 38-39`, `TokenExchangeOptionsValidator.cs:61-63`). Production sets neither the age nor `ClockSkewSeconds` (30 by default), so a token is refused from an age of 86,430 seconds.
- The MCP server asks `ManagedIdentityCredential` for its token on every exchange (`Mcp/src/Authentication/McpActorCredential.cs:97-113`). MSAL serves its cached token until five minutes before `exp`, an age of 86,400 seconds, then asks the endpoint again. If the endpoint returns the same token in its last five minutes, its age passes 86,430 and every exchange is refused until the endpoint renews it: up to about 4.5 minutes per day. MSAL's refresh at half the lifetime does not help, because the endpoint returns its cached token.
- Tests: `ActorAuthenticatorTests` (86,400 and 86,430 accepted, 86,431 refused under 1,440, lines 80-86) and `TokenExchangeOptionsTests` (the default 1,440, line 34; 1,440 valid and 1,441 not, lines 210-214). `authentication.md:799` and `:1054` describe the age.

### The admin UI

- `TrustedIssuerDialog.vue:271-276`: the help "60 to 86,400. Empty: 3,600." and `<UInputNumber :min="60" :max="86400">`. Reka's number field clamps to `max` when the input commits, so a template value above it turns into 86,400 on blur.
- `mock/federation.ts:194-197`: the mock's range check and message repeat 60 and 86,400.
- `utils/federation.ts:290-302`: the template "Azure managed identity" fills in `maxTokenLifetimeSeconds: 86_400`, and its help says "Managed identity tokens are cached for 24 hours." No constant holds the range.
- `formatLifetime` (`utils/federation.ts:415-427`) shows the largest whole unit: 86,700 would read "1445 min" in the trusted issuers table.
- Tests pin the old values: the mock's message (`test/unit/access/federation.test.ts:244`) and the template's value in the e2e test (`test/e2e/access.spec.ts:383`, `/^86,?400$/`).

### The admin UI's automation tests

- `FederationTests.TrustedIssuers_TemplatesAndValidation_GuideInput`, Testiny case 206 (ACC-FED-02), step 2, expects the template's lifetime through `Lifetime86400()`, `^86,?400$` (`UI.Admin.AutomationTests/src/Tests/Access/FederationTests.cs:138, 453-454`).
- The step's expected result in Testiny, and its snapshot in `Narration/case-steps.json:2427`, say "lifetime '86,400'". The `Narration` tests compare step numbers only, so a stale text fails nothing, but recordings and their QA review take the expected results from Testiny.

### The documentation

- `docs/Platform/Storyteller/authentication.md`: the range (line 1598), "with no skew" missing from the checks (line 1639), the risk "Long-lived managed identity tokens" with 86,400 (line 1789), the Azure recipe's "Lifetime: 86,400" (line 1903) and its command `--max-lifetime 86400` (line 1917); the actor's age (lines 799 and 1054).
- `docs/Platform/Deployment/runbook-exhibition.md`: the bullet "The lifetime of a managed identity token" (line 41), the API prerequisite of step 0 (line 51), the issuer of step 6 with `--max-lifetime 86400` and its paragraph and check (lines 301-310, 340), and the "Stop here" paragraph of step 7 (line 398).
- `docs/Platform/Exhibition/exhibition.md:907`: "the API takes a maximum of 86,400 for a trusted issuer".
- `src/Platform/Deployment/README.md:261` and `scripts/New-MachineFederationApplication.ps1` (its help, lines 18-20, and the hint it prints, line 134) say "a maximum token lifetime that covers the token's exp - iat" without a number.

Unrelated values of 86,400 stay: the step-up's `stepUpMaxAgeSeconds` and `Auth:StepUp:MaxAge`, the SDK's own cap on `expires_in` (`TokenEndpointClient.MaxTokenLifetimeSeconds`), the day constants of the admin UI's mocks, and the historical specs.

## Proposed Changes

### 1. The bound of a trusted issuer's maximum: 90,000 seconds

`FederationValidation.MaxTokenLifetimeSeconds = 90000` (25 hours). `MinTokenLifetimeSeconds` (60) and `DefaultMaxTokenLifetimeSeconds` (3,600) stay. The comment above the three constants says why the bound is 25 hours: a managed identity token lives 24 hours and its `iat` lies five minutes before the issuance, so its `exp - iat` is 86,700, and the API compares it without skew; the hour above that leaves room for a token that lives a little longer.

`ValidateIssuer` keeps its interpolated message, which becomes "The maximum token lifetime must be between 60 and 90000 seconds.". Nothing is stored differently: the member stays a nullable integer, and no migration is needed. An issuer stored with 86,400 keeps it and still refuses managed identity tokens until an Administrator sets 86,700.

**Not proposed: a skew on the lifetime check.** It would loosen the check for every issuer, also those whose tokens live an hour. The higher bound applies only to an issuer that an Administrator sets that high.

**Security.** The bound caps how long a leaked platform token can be exchanged. Raising it widens that window by up to one hour, and only for issuers set above 86,400. For a managed identity the window grows by five minutes over today's documented 86,400, which never worked. `authentication.md` says so (section 7).

### 2. The refusal names the token's lifetime

`IssuerTokenVerifier.CheckPolicy` refuses with `the token lives {lifetime} seconds, longer than {maxLifetime}`, the lifetime as a whole number in the invariant culture. The reason is logged only, with the machine id and the issuer's name (subject tokens) or after "the client assertion is refused:" (actor client assertions), never returned to the client and never with the token. A refusal in the API's log is then the measurement an operator lacks: the exhibition's runbook reads it in step 7 (section 7). The class comment says that a machine's platform token lives at most its issuer's maximum, an hour unless set, at most 25 hours, compared without skew.

### 3. The model's comment and the CLI's option

- `FederatedIssuer.MaxTokenLifetimeSeconds`: "Null: 3600. Range 60..90000; 86700 for an Azure managed identity." No attribute is added, so the OpenAPI documents and both SDKs stay as they are.
- `--max-lifetime`: "The longest accepted lifetime (exp - iat) of a platform token in seconds, 60 to 90000 (86700 for an Azure managed identity). Default: 3600."

### 4. The actor token's age: 25 hours

`TokenExchangeOptions.MaxActorTokenAgeMinutesLimit = 1500`, so the default `MaxActorTokenAgeMinutes` and the validator's upper bound become 1,500 minutes, the same 25 hours as section 1. The comment of `MaxActorTokenAgeMinutes` says why: a managed identity token lives 1,445 minutes from its `iat`, and the identity endpoint may hand it out until its `exp`; 1,440 would refuse it in its last minutes.

A managed identity token then stops at its own `exp`, as it would without the age check; the age check still limits workload tokens that live longer than 25 hours. A deployment that set 1,440 keeps it. No Bicep or setting changes: production takes the new default with the API's next deployment.

### 5. The admin UI

- `utils/federation.ts` exports the API's range once: `tokenLifetimeRange = { min: 60, max: 90_000, default: 3600 } as const`, with a comment that it mirrors `FederationValidation`.
- `TrustedIssuerDialog.vue` takes `:min`, `:max`, the placeholder and the help from it: "The longest accepted exp − iat of a platform token, 60 to 90,000. Empty: 3,600." (numbers grouped as in English).
- `mock/federation.ts` refuses a lifetime outside the range with the API's message, built from the same constants without grouping: "The maximum token lifetime must be between 60 and 90000 seconds.".
- The template "Azure managed identity" fills in `86_700`. Its help: "Managed identity tokens are cached for 24 hours, and their iat lies 5 minutes before the issuance, so exp − iat is 86,700."
- `formatLifetime` shows hours and minutes above an hour when the value is whole minutes: 86,700 reads "24 h 5 min", 5,400 "1 h 30 min"; whole hours, minutes below an hour and seconds stay as they are.
- Tests: the mock's new message, 90,000 and 86,700 accepted and 90,001 refused by the mock, the Azure template's 86,700 and every template inside the range, `formatLifetime` of 86,700 and 90,000, and the e2e step `/^86,?700$/`.

### 6. The admin UI's automation tests and case 206

- `FederationTests.cs`: `Lifetime86700()`, `^86,?700$`, at step 2 of case 206. No `RegexOptions`, so the `Checks` category stays green.
- Testiny case 206 (project 2SP), step 2: "lifetime '86,700'", edited with the rich text read and written as XML. `Narration/case-steps.json:2427` follows, with its `readOn` set to the day of the edit (the precedent is `52f073010`).
- The pull request's routine for a changed automated test: the recording of case 206 with `scripts/Record-Tests.ps1`, its table in the description, if Docker is available; otherwise the description says it is still to be recorded.

### 7. The documentation

- `authentication.md`:
  - The issuer's fields: 60 to 90,000 (25 hours), compared with no skew; 86,700 for an Azure managed identity. The checks of a platform token: "with no skew".
  - "Long-lived managed identity tokens": 86,700, why, and that no issuer takes more than 90,000.
  - The Azure recipe: "Lifetime: 86,700", the evidence in one sentence (every decoded managed identity token that is published lives 86,700 seconds; Microsoft documents the 24-hour cache, not the number), and that a refusal in the API's log names the token's lifetime; the command with `--max-lifetime 86700`.
  - The actor's age: 25 hours by default, 5 to 1,500, and why.
- `runbook-exhibition.md`:
  - "What is not verified yet": the lifetime is still not measured on this platform's identities; 86,700 is what every published token has, step 6 sets it, the API takes up to 90,000 since 424-419, and step 7 shows a longer token's lifetime in the API's log.
  - Step 0: the API must be a build with 424-419. A check that compares the commit of `GET v1/health/build` with the commit that raised the bound (found with `git log -S`), and the fallback check of step 6: an older build answers its issuer command with `400` "… between 60 and 86400 seconds.".
  - Step 6: `--max-lifetime 86700`, its paragraph without "the API takes no larger maximum", and the check's `86700 s`.
  - Step 7: no "Stop here". The reason "the token lives N seconds, longer than 86700" means the identity's tokens live longer than expected: run the issuer command of step 6 again with N, up to 90,000, then restart the Director as the next paragraph says.
- `exhibition.md:907`: the runbook sets 86,700, the API takes up to 90,000.
- `src/Platform/Deployment/README.md` and `New-MachineFederationApplication.ps1` (help and printed hint): a maximum token lifetime of 86,700 seconds.

### 8. Tests

- `FederationValidationTests`: null, 60, 3,600, 86,400, 86,700 and 90,000 accepted; 0, 59 and 90,001 refused with the literal message "… between 60 and 90000 seconds.".
- `SubjectTokenVerifierTests`: a managed identity token (`iat = nbf = now - 300`, `exp = now + 86,400`) is refused under 86,400 and 86,699 with the reason "the token lives 86700 seconds, longer than 86400" in the log, and accepted under 86,700 and under the bound. The existing 2-hour test checks its reason too.
- `FederationHttpTests`: a PUT with 86,700 and one with the bound are stored; one with 90,001 is `400 InvalidFederation` with the message and stores nothing.
- `ActorAuthenticatorTests`: with the default options, a managed identity token in its last minute (`iat = now - 86,640`, `exp = iat + 86,700`) is accepted; the age boundaries under 1,500 (90,000 and 90,030 accepted, 90,031 refused); the 1,440 cases stay.
- `TokenExchangeOptionsTests`: the default is 1,500; 1,440 and 1,500 are valid, 1,501 is not.
- The admin UI's unit and e2e tests of section 5, and the automation test of section 6.

Tests use literal boundaries, so a wrong constant cannot make them pass.

### 9. Delivery

Four commits after this spec: the API and the CLI (sections 1-3 with their tests), the actor's age (section 4), the admin UI and its automation test with case 206 (sections 5-6), the documentation (section 7). Then a review under `specs/reviews/`.

Not in this change:

- A measurement on this platform's identities. The exhibition's first exchange is the measurement: accepted under 86,700, or refused with the token's lifetime in the API's log. The review and the issue say so.
- The OpenAPI documents and the SDKs: the member carries no range.
- The historical specs and reviews that say 86,400 or 1,440.
