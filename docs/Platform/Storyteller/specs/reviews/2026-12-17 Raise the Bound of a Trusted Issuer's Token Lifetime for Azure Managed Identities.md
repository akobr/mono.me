# Raise the Bound of a Trusted Issuer's Token Lifetime for Azure Managed Identities

Linear: [424-419](https://linear.app/424fun/issue/424-419/raise-the-apis-bound-for-a-federated-tokens-lifetime-so-azure-managed). Pull request: [#267](https://github.com/akobr/mono.me/pull/267).

## Overview

This review covers the whole of [the spec](../2026-12-17%20Raise%20the%20Bound%20of%20a%20Trusted%20Issuer's%20Token%20Lifetime%20for%20Azure%20Managed%20Identities.md), delivered in one pull request. A trusted issuer now takes a maximum token lifetime of up to 90,000 seconds (25 hours), so an Administrator can set 86,700, the `exp - iat` of an Azure managed identity's token, which the old bound of 86,400 refused for every such issuer. A refusal of a token that lives too long now names its lifetime in the API's log, which makes the exhibition's first exchange the measurement of this platform's own identities. The MCP server's actor token may be 25 hours old by default, so its managed identity token is accepted until its own `exp`. The admin UI's dialog, its Azure template, the CLI's option, Testiny case 206 with its automated test, and the documentation follow. The lifetime was not measured on this platform's identities: section 9 says why and what stands in for it.

## What Was Done

### 1. The bound of a trusted issuer's maximum: 90,000 seconds

As planned. `FederationValidation.MaxTokenLifetimeSeconds = 90000` (`Backend.Core/src/Accessing/Federation/FederationValidation.cs`), with a comment that says why 25 hours: the token's `iat` lies five minutes before its issuance, so a 24-hour token has `exp - iat` = 86,700, compared without skew, and the hour above it leaves room. `ValidateIssuer` keeps its interpolated message: "The maximum token lifetime must be between 60 and 90000 seconds.". Nothing is stored differently, no migration. No skew was added to the lifetime check.

### 2. The refusal names the token's lifetime

`IssuerTokenVerifier.CheckPolicy` (`Access.Federation/src/IssuerTokenVerifier.cs`) refuses a token with `iat` with "the token lives {lifetime} seconds, longer than {maxLifetime}", the lifetime rounded up to whole seconds in the invariant culture (`string.Create(CultureInfo.InvariantCulture, …)`).

Beyond the spec: a token **without** `iat` is measured from now, so its lifetime is not its real one; its reason says "the token has no iat and expires in more than {maxLifetime} seconds" rather than a misleading number (found by the review, see below). The class comment says that a platform token lives at most its issuer's maximum (an hour unless set, at most 25 hours, 86,700 for an Azure managed identity, without skew), that an actor's token is limited by its age, that a client assertion lives a minute, and that a refusal names the token's lifetime so the log shows what an issuer needs. The reason is logged only, never returned to the client and never with the token.

### 3. The model's comment and the CLI's option

As planned. `FederatedIssuer.MaxTokenLifetimeSeconds` (`Abstractions.Access/src/Model/FederatedIssuer.cs`): "compared without skew. Null: 3600. Range 60..90000; 86700 for an Azure managed identity (24 hours, iat five minutes before the issuance)". No attribute, so the OpenAPI documents and both SDKs did not change. `sform account machine issuer set --max-lifetime` (`Cli/src/Commands/MachineAccess/MachineIssuerSetCommand.cs`): "… 60 to 90000 (86700 for an Azure managed identity). Default: 3600."

### 4. The actor token's age: 25 hours

As planned. `TokenExchangeOptions.MaxActorTokenAgeMinutesLimit = 1500` (`Backend.Core/src/Accessing/TokenExchangeOptions.cs`), so the default and the validator's upper bound are 1,500 minutes; the comment of `MaxActorTokenAgeMinutes` says that a managed identity token lives 1,445 minutes from its `iat` and that the identity endpoint may hand it out until its `exp`, so 1,440 would refuse the MCP server's token in its last minutes. No Bicep parameter or app setting changed; production takes the default with the API's next deployment. The comment of the token exchange's settings in `Deployment/modules/functions.bicep` now says "actor tokens up to 25 hours old" (it said 24), and so does `cookbook-azure-production.md`.

### 5. The admin UI

As planned (`src/Platform/ui.admin/src`):

- `app/utils/federation.ts`: `tokenLifetimeRange = { min: 60, max: 90_000, default: 3600 } as const`, documented as the mirror of `FederationValidation`; the template "Azure managed identity" fills in `86_700` with the help "… and their iat lies 5 minutes before the issuance, so exp − iat is 86,700."; `formatLifetime` shows hours and minutes above an hour when the value is whole minutes ("24 h 5 min", "1 h 30 min"), whole hours, minutes and seconds as before.
- `app/components/access/TrustedIssuerDialog.vue`: `:min`, `:max`, the placeholder and the help from `tokenLifetimeRange`, the numbers grouped with `Intl.NumberFormat('en-US')`: "The longest accepted exp − iat of a platform token, 60 to 90,000. Empty: 3,600."
- `app/mock/federation.ts`: the range check and the API's message, built from the same constants.
- Tests (`test/unit/access/federation.test.ts`, `test/e2e/access.spec.ts`): `formatLifetime` of 86,700, 90,000, 5,400 and 3,630; the range, the Azure template's 86,700 and every template inside the range; the mock's message, 90,001 refused, 86,700 and 90,000 accepted; the e2e step `/^86,?700$/`. Beyond the spec, a dialog test that types 90,000 into the number field, saves, and finds 90,000 in the mock's database: the field clamps to `max` on blur, so a wrong `max` would fail it.

### 6. The admin UI's automation tests and case 206

As planned. `Tests/Access/FederationTests.cs`: `Lifetime86700()`, `[GeneratedRegex("^86,?700$")]`, without `RegexOptions`. Testiny case 206 (project 2SP), step 2: "lifetime '86,700'", read and written as XML; `Narration/case-steps.json` follows with `readOn` 2026-12-17. The `Narration` and `Checks` categories pass.

The recording routine ran with `scripts/Record-Tests.ps1` (selection `Changed`, which selected only `FederationTests.TrustedIssuers_TemplatesAndValidation_GuideInput`, case 206): the test passed on commit `b40fa25`, and its recording went to case 206 with its QA review. Claude's verdict is "covered" for all seven steps; step 2 is backed by the check of the lifetime field, `/^86,?700$/`. Its notes on steps 3 and 6 (the title of the Kubernetes alert is not checked, and the check of step 6 is not tied to the alert) are about checks this change did not touch. The table is in the pull request's description.

### 7. The documentation

As planned:

- `docs/Platform/Storyteller/authentication.md`: the issuer's range 60 to 90,000 (25 hours), compared with no skew, 86,700 for an Azure managed identity; "with no skew" in the checks of a platform token; the refusal's reason with an example; "Long-lived managed identity tokens" with 86,700 and the bound; the Azure recipe with "Lifetime: 86,700", the evidence, and `--max-lifetime 86700`; the actor's age, 25 hours by default, 5 to 1,500, and why a value below 1,445 refuses the MCP server's token near its end.
- `docs/Platform/Deployment/runbook-exhibition.md`: "What is not verified yet" (still not measured here; 86,700 is what the published tokens have; the API takes up to 90,000 since 424-419); step 0 needs a build with 424-419 and has a check that compares the commit of `GET v1/health/build` with the commit that raised the bound (`git log -S` and `git merge-base --is-ancestor`, with what its exit codes mean), and the fallback of step 6 (`400` "… between 60 and 86400 seconds." from an older build); step 6 sets 86,700; step 7 no longer stops: the reason "the token lives N seconds, longer than 86700" tells the operator to set N, up to 90,000, restart the Director, and correct the runbook and the recipe.
- `docs/Platform/Exhibition/exhibition.md`, `docs/Platform/Deployment/cookbook-azure-production.md`, `src/Platform/Deployment/README.md` and `scripts/New-MachineFederationApplication.ps1` (its help and printed hint, `--max-lifetime 86700`).

The evidence in the recipe is worded as what it is: the managed identity tokens published since 2020 (decoded on Azure VMs, Container Apps Jobs and Container Instances, and reported as 24 hours and 5 minutes on Functions) have 86,700; Microsoft documents the 24-hour cache, not the number; in 2018 and 2019 these tokens lived 8 hours.

### 8. Tests

As planned, with literal boundaries:

- `Backend.Core/test/FederationValidationTests.cs`: null, 60, 3,600, 86,400, 86,700 and 90,000 accepted; 0, 59, 90,001 and `int.MaxValue` refused with the literal message.
- `Access.Federation/test/SubjectTokenVerifierTests.cs`: `ManagedIdentityToken_NeedsAMaximumOf86700` (refused under 86,400 with "the token lives 86700 seconds, longer than 86400" in the log, and under 86,699; accepted under 86,700 and 90,000); the 2-hour test checks its reason; beyond the spec, `TokenASecondLongerThanTheIssuersMaximum_IsRefused` (90,001 under the bound).
- `Api.Functions/test/FederationHttpTests.cs`: a PUT with 86,700 and with 90,000 is stored; 90,001 is `400 InvalidFederation` with the message, and nothing is stored.
- `Access.Federation/test/ActorAuthenticatorTests.cs`: `ManagedIdentityToken_InItsLastMinute_IsAcceptedByDefault`; the age rows under 1,500 (90,000 and 90,030 accepted, 90,031 refused); the client assertion without `iat` checks its new reason.
- `Backend.Core/test/TokenExchangeOptionsTests.cs`: the default 1,500; 1,440 and 1,500 valid, 4 and 1,501 not.

Runs: `Backend.Core/test` (1,697), `Access.Federation/test` (536), `Api.Functions/test` in Debug (4,543) and Release (4,542 and one skip), `Mcp/test` (809), `Cli/test` (2,593), the `Coverage` checks of `Cli.AutomationTests`, the `Narration` and `Checks` categories of `UI.Admin.AutomationTests`, the admin UI's Vitest suite (157 files, 3,297 tests), `npm run lint`, `npm run build`, and the Playwright trusted issuer flows on desktop and mobile; PSScriptAnalyzer on the changed script and `az bicep build` of `main.bicep`. All passed.

### 9. Delivery

Five commits after the spec instead of four: the API and the CLI, the actor's age, the admin UI with its automation test and case 206, the documentation, and the fixes of the review. Then this review.

**The review.** Before the pull request, a review of the change (correctness, security, documentation) found and fixed:

- The reason of a token without `iat` named a lifetime measured from now, not the token's (section 2).
- The Bicep comment and the cookbook still said actor tokens up to 24 hours old (section 4).
- The runbook's evidence said "every published token", more than the sources show; it now names them (section 7).
- `authentication.md` said that "a lower value" than 1,500 refuses the MCP server's token near its end; only a value below 1,445 does.
- The runbook's build check now says what an exit code other than `0` and `1` means.

A review of the pull request found one more: the build check took the newest commit that `git log -S` finds, which, once the bound changes again, is the commit that changed it, so a production build with the bound of 90,000 would fail the check. It now takes the oldest (`@(git log --reverse … -S …)[0]`; `-1` with `--reverse` would still give the newest, as the limit applies before the order is reversed). The review's other points were left as they are: by design, the actor's age does not limit a managed identity token before its `exp` (section 4; a default of about 1,446 would not change that), the admin UI copied the range before this change too (in two places, now one), and checking it against the API would need a range in the OpenAPI documents, which no member of the model has, and the change of `formatLifetime` is intended (section 5).

**Not measured.** The lifetime of this platform's managed identity tokens was not decoded: the services' images have no shell, and a token of the production identities is a credential that no tool output should hold. The value comes from the published decodes (section 7), and the change makes the exhibition's first exchange the measurement: accepted under 86,700, or refused with the token's lifetime in the API's log, which step 7 of the runbook turns into the issuer's maximum, up to 90,000.

Not in this change, as planned: the OpenAPI documents and the SDKs (the member has no range), and the historical specs and reviews that say 86,400 or 1,440.
