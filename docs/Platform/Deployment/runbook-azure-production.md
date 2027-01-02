# Runbook: Deploy the Production Environment of the 2S Platform

The whole first deployment of production, in order: what you run, what you do by hand in between, every `what-if` with what it must show, and the checks after each step. It runs the Bicep templates and scripts of [`src/Platform/Deployment`](../../../src/Platform/Deployment/README.md). For the reasons behind a setting, see the [cookbook](cookbook-azure-production.md): its step numbers are given in brackets (e.g. **[C5a]**).

Everything is PowerShell 7.4+ on Windows. Lines starting with `#` are comments; replace `<…>` with your values.

| Phase | What | Mostly | Waits |
| --- | --- | --- | --- |
| 0 | Prerequisites | you | — |
| 1 | The subscription | portal + script | provider registration, a few minutes |
| 2 | First run of `main.bicep` | template | about 10 minutes |
| 3 | The partition key probe | script | — |
| 4 | Entra applications, second run | scripts + template | — |
| 5 | WorkOS production | dashboard | — |
| 6 | DNS records | your DNS provider | propagation, minutes to an hour |
| 7 | Custom domains (`domains.bicep`) | template | certificate, up to 10 minutes |
| 8 | AuthKit client id, third run | template | — |
| 9 | Sentry and PostHog | dashboards | — |
| 10 | GitHub environment | script | — |
| 11 | **After the blockers are merged**: API (its workflow), database, admin UI | workflow + build + deploy | your approval |
| 12 | Verify | checks | Cost Management, a day |

Phases 1–10 can be done now. Phase 11 waits for [424-230](https://linear.app/424fun/issue/424-230/store-all-organizations-in-one-shared-cosmos-db-container-remove-the) (shared `organizations` container) and [424-232](https://linear.app/424fun/issue/424-232/turn-off-machine-credential-kinds-per-deployment) (`MachineAuth:DisabledCredentialKinds`) on `main`.

## Reading a what-if

Every template run below is preceded by its `what-if`. Run it, compare with the **Expect** list of the step, and only then run `create`.

- **Stop** on any `Delete`, and on any `Modify` of the Cosmos DB account (`enableFreeTier`, `backupPolicy`, `locations`) or of the vault (`enablePurgeProtection`, `enableRbacAuthorization`, `sku`) after the first run.
- **Ignore** noise: what-if often lists properties of `Microsoft.Web/sites` and `serverfarms` that ARM fills in itself (`siteConfig.*`, `kind`, `reserved`) as changes, and values computed during the deployment (`listKeys()`, ids of new resources) as unknown.
- `--exclude-change-types NoChange Ignore` below keeps the output to what changes.

## 0. Prerequisites

**Accounts and rights**

- **Owner** of the subscription that becomes `prod-42fornet-sub`, and **Application Administrator** (or Global Administrator) of its Entra tenant.
- Access to the DNS zone of `42for.net`.
- The WorkOS dashboard (environment **Production**), Sentry (EU, `de.sentry.io`) and PostHog (EU cloud).
- Admin of the GitHub repository `akobr/mono.me`.

**Tools**

```powershell
$PSVersionTable.PSVersion          # 7.4 or newer
az version                         # azure-cli 2.71 or newer
az bicep install; az bicep upgrade
gh --version
# Only to store the WorkOS API key from the shell (phase 8; the portal needs nothing):
Install-Module Az.Accounts, Az.KeyVault -Scope CurrentUser   # Connect-AzAccount, Set-AzKeyVaultSecret
dotnet --version                   # 10.0.401 or newer (phase 3 and 11)
node --version                     # v24 (phase 11, the admin UI)
```

**The checkout.** Until [PR #183](https://github.com/akobr/mono.me/pull/183) is merged, work on its branch; afterwards on a short branch from `main` (the parameters file gets commits in phases 4 and 8):

```powershell
git fetch origin
git switch feat/424-231; git pull                                   # while PR #183 is open
# or, after it is merged: git switch --no-track -c chore/prod-environment-ids origin/main   (no pull: origin/main is fresh)
cd src/Platform/Deployment
```

**Every new terminal** needs these two variables (the only personal values; the repository doesn't hold them):

```powershell
az login
az account set --subscription prod-42fornet-sub     # after phase 1; az login may pick another subscription
$env:PLATFORM_OWNER_EMAIL = '<your email for the budget alerts>'
$env:PLATFORM_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
```

Check that the parameters compile:

```powershell
az bicep build-params --file parameters/prod.bicepparam --stdout > $null; "ok"
```

**Before the first run, check `budgetStartDate`** in `parameters/prod.bicepparam`: it must be the first day of the current month (or a later one). Fix and commit it if the month has changed since `2026-11-01`; afterwards never change it.

## 1. The subscription [C1]

**By hand, in the portal:**

1. **Subscriptions → your free subscription → Upgrade** to pay-as-you-go (keeps the credit and the 12-month free services; lifts the Flex Consumption quota).
2. **Rename** it to `prod-42fornet-sub`.
3. Make sure **no Cosmos DB account exists** in it (the free tier goes to the first one).

**Run:**

```powershell
./scripts/Initialize-Subscription.ps1 -Subscription prod-42fornet-sub
```

**Expect:** the providers registered, `Flex Consumption is offered in swedencentral.`, and `No Cosmos DB account has the free tier yet`. If it stops, don't continue: a missing Flex region means the region decision is revisited; a taken free tier means another account has to go first.

## 2. First run of `main.bicep` [C2–C9]

Creates the resource group, the budget, the identity, Log Analytics and Application Insights, Cosmos DB (**free tier, irreversible**), the storage account, the Key Vault (**purge protection, irreversible**), the Function App and the Static Web App.

**What-if:**

```powershell
az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect: only `Create`**, about 25 resources:

- `prod-2s-eusec-rg`, the budget `prod-2s-budget` (5, alerts to your email);
- `prod-2s-api-mi`, `prod-2s-log`, `prod-2s-api-appi`;
- `prod-2s-42fornet-cdb` with **`enableFreeTier: true`**, `backupPolicy.type: Continuous`, `capacity.totalThroughputLimit: -1` (no limit until phase 11.2), and the lock `do-not-delete`;
- `prod2s42fornetsa` with `allowSharedKeyAccess: false`, containers `deployments` and `configuration-transfers`, three role assignments;
- `prod-2s-42fornet-kv` with `sku.name: premium`, `enablePurgeProtection: true`, `enableRbacAuthorization: true`, the lock, the secret `cosmos-connection`, three role assignments;
- `prod-2s-api-asp` (`FC1`), `prod-2s-api-fa` with `siteScopedCertificatesEnabled: true` and its `appsettings` (**no** `Auth__AuthKit__ClientId`, **no** `KeyValues__Protection__Byok__ClientId`, **no** `Sentry__Dsn` and **no** `Exhibition__*` yet; the four `Legal__*` of the agreements), two `basicPublishingCredentialsPolicies`;
- `prod-2s-app-swa` (Free, `eastus2`: metadata only, West Europe, the only European one, refuses new tenants);
- two role assignments for you (Key Vault Administrator, Storage Blob Data Contributor).

**Run:**

```powershell
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
```

If it fails part-way, read the error, fix the cause and run the same command again: every step is idempotent. Never delete the resource group (the locks refuse it anyway).

**Check:**

```powershell
az cosmosdb show -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb `
  --query "{freeTier:enableFreeTier, backup:backupPolicy.type, limit:capacity.totalThroughputLimit}" -o table   # True Continuous -1
az keyvault show -n prod-2s-42fornet-kv `
  --query "{purge:properties.enablePurgeProtection, rbac:properties.enableRbacAuthorization, sku:properties.sku.name}" -o table   # True True premium
az storage account show -n prod2s42fornetsa --query allowSharedKeyAccess    # false
az lock list -g prod-2s-eusec-rg -o table                                  # the account and the vault
az consumption budget show --budget-name prod-2s-budget --query "{amount:amount, start:timePeriod.startDate}" -o table
```

In the portal (**Cost Management → Budgets**) the budget shows four alert conditions. The Function App has no code yet; a few `403` logs right after its first start are role assignments still propagating.

## 3. The hierarchical partition key probe [C5a]

Once, **before DbCreator ever runs**, while the account has no database. The probe comes with 424-230; until it is merged, run it from a worktree of that branch (from the repository root):

```powershell
cd ../../..                                            # the repository root
git fetch origin feat/424-230
git worktree add ../mono.me-hpk-probe origin/feat/424-230
Push-Location ../mono.me-hpk-probe

$key = az cosmosdb keys list -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb --query primaryMasterKey -o tsv
dotnet run src/Platform/Storyteller/scripts/hpk-probe/hpk-probe.cs -- `
  --endpoint "https://prod-2s-42fornet-cdb.documents.azure.com:443/" --key $key --label "Azure, Sweden Central" |
  Tee-Object -FilePath ../hpk-probe-azure-swedencentral.txt
Remove-Variable key

Pop-Location
git worktree remove ../mono.me-hpk-probe
cd src/Platform/Deployment
```

**Expect:** `19 passed, 0 failed`. **Then:** attach `hpk-probe-azure-swedencentral.txt` to 424-230, and check that the probe removed its database (its 1000 RU/s and DbCreator's 1000 RU/s together would leave the free tier):

```powershell
az cosmosdb sql database list -g prod-2s-eusec-rg -a prod-2s-42fornet-cdb --query "[].name" -o tsv   # nothing
```

## 4. Entra applications and the second run [C11]

**Run:**

```powershell
./scripts/New-ByokApplication.ps1                       # prints the application id
$deployment = ./scripts/New-DeploymentApplication.ps1
$deployment                                             # ClientId, PrincipalId, TenantId, SubscriptionId
```

**By hand:**

1. In `parameters/prod.bicepparam` set `byokClientId = '<application id of 2S Platform Customer Keys>'` and `deploymentPrincipalId = '<$deployment.PrincipalId>'`.
2. Commit and push: `git commit -am "chore(platform): the Entra application ids of production (424-231)"`, `git push -u origin HEAD` (the first push of a new branch sets its upstream).
3. Note `$deployment.ClientId` for phase 10 (running the script again prints it again).
4. In the Entra admin center, **App registrations → 2S Platform Customer Keys → Branding & properties**: start **publisher verification** (a Microsoft Partner Network id) before the first BYOK customer.

**What-if:**

```powershell
az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect:**

- `Modify` of `prod-2s-api-fa/appsettings`: `+ KeyValues__Protection__Byok__ClientId`, nothing removed;
- `Create` of three role assignments for the deployment identity: Website Contributor on `prod-2s-api-fa`, Key Vault Secrets User on `…/secrets/cosmos-connection`, Storage Blob Data Contributor on `…/containers/deployments`;
- nothing else (a `Modify` of the budget or the site without a real value change is noise).

**Run:**

```powershell
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
```

**Check:**

```powershell
az ad app federated-credential list --id <BYOK application id> --query "[].{name:name, subject:subject}" -o table
az role assignment list --assignee $deployment.PrincipalId --all --query "[].{role:roleDefinitionName, scope:scope}" -o table
```

## 5. WorkOS production [C13]

**By hand, WorkOS dashboard, environment Production:**

1. **No custom domain yet** (about 99 USD a month; added before the first customer, [424-247](https://linear.app/424fun/issue/424-247/add-the-custom-authkit-domain-auth42fornet-before-the-first-customer)). Note the environment's **AuthKit domain** (`<subdomain>.authkit.app`, under **Domains**) for `authKitDomain` in phase 8. Until the custom domain exists, the issuer the API checks is `https://api.workos.com/user_management/<client id>` and the admin UI keeps its session in `localStorage` ([decisions](decisions.md#without-the-custom-authkit-domain-until-the-first-customer)).
2. **Applications**: name the default application `2S Platform` and note its **client id** (`client_…`): phase 8 and phase 11. Later 42for.net products get their own applications in this environment (one login, one account).
3. **JWT template**:

   ```json
   {
     "aud": "https://2s.42for.net",
     "email": {{ user.email }},
     "email_verified": {{ user.email_verified }},
     "name": "{{ user.first_name }} {{ user.last_name }}"
   }
   ```

   `aud` must equal the API's `Auth__AuthKit__Audience` (`https://2s.42for.net`, the default of `main.bicep`). The template is shared by every application of the environment; before a second product signs users in, the API accepts only the audiences of the 2S applications (`authKitAudiences`), and enabling Multiple Applications changes the `aud` ([decisions](decisions.md#one-workos-environment-for-the-products-of-42fornet)). Don't enable Multiple Applications in production, or create a second application there, except as [Enabling Multiple Applications in WorkOS](#enabling-multiple-applications-in-workos) says.
4. **Redirects**: redirect URI `https://app.2s.42for.net/callback`, sign-out URI `https://app.2s.42for.net/login`, allowed origin `https://app.2s.42for.net`.
5. **CLI Auth** on.
6. **Invitation link**: `https://app.2s.42for.net/invitations/accept`.
7. **Your own account**: sign up once in production; note its user id (`user_01…`): `baseAccount__id` in phase 11 and `-BaseAccountId` in phase 10.
8. Optional, for invitation emails: create an **API key** (`sk_…`) and keep it for phase 8.
9. **User impersonation off**: **Authentication → Features**, the "User impersonation" card stays disabled. That is the default. The setting is per environment, and only an Admin can turn it on. The API refuses impersonation tokens anyway ([How AuthKit tokens are checked](../Storyteller/authentication.md#how-authkit-tokens-are-checked)).
10. **Dashboard members**: one or two named people, each with the least role that does the job and with MFA, or SSO through an identity provider that enforces MFA. SSO needs a verified domain, and with directory sync the members are managed in the identity provider. A member can change a user's email and then sign in as that user ([decisions](decisions.md#who-can-sign-in-as-a-user-the-workos-trust-boundary)).
11. **Multi-factor authentication: Required**, as the [MFA policy](../Storyteller/authentication.md#mfa-policy) asks for every sign-in without SSO (Magic Auth here): every user enrols a factor (TOTP) at the next sign-in, yours included. Note the day in the ISO 27001 notes, kept outside the repository. Staging stays without MFA for the automation pools. **Impersonation** stays off.

## 6. DNS records [C12]

**Get the Azure records:**

```powershell
az deployment sub show --name prod-2s-main --query properties.outputs.dnsRecords.value -o table
```

**By hand, in the zone `42for.net`** (TTL 300 s until everything works):

| Name | Type | Value |
| --- | --- | --- |
| `api.2s` | CNAME | `prod-2s-api-fa.<…>.azurewebsites.net` (output) |
| `asuid.api.2s` | TXT | the `customDomainVerificationId` (output) |
| `app.2s` | CNAME | `<…>.azurestaticapps.net` (output) |
| | | any verification record WorkOS asks for |

**Wait until they resolve:**

```powershell
Resolve-DnsName api.2s.42for.net -Type CNAME -Server 1.1.1.1
Resolve-DnsName asuid.api.2s.42for.net -Type TXT -Server 1.1.1.1
Resolve-DnsName app.2s.42for.net -Type CNAME -Server 1.1.1.1
```

(The `auth` record comes with the custom AuthKit domain later, see "Adding the custom AuthKit domain".)

## 7. Custom domains with `domains.bicep` [C10]

**What-if:**

```powershell
az deployment group what-if --name prod-2s-domains --resource-group prod-2s-eusec-rg `
  --template-file domains.bicep --parameters parameters/prod.domains.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect: only `Create`**: `prod-2s-api-fa/api.2s.42for.net` (hostname binding), `prod-2s-api-fa/api.2s.42for.net` (certificate), `prod-2s-app-swa/app.2s.42for.net` (custom domain). Nested binding deployments may show as unknown.

**Run:**

```powershell
az deployment group create --name prod-2s-domains --resource-group prod-2s-eusec-rg `
  --template-file domains.bicep --parameters parameters/prod.domains.bicepparam
```

The certificate takes up to 10 minutes. **If ARM refuses the managed certificate** of the Function App, add the domain in the portal instead: **prod-2s-api-fa → Custom domains → Add custom domain**, "App Service Managed Certificate"; the Static Web App's domain from the template stays.

**Check:**

```powershell
curl.exe -sI https://api.2s.42for.net/api/v1/auth/configuration   # any HTTP status (404/503 before phase 11), no TLS error
curl.exe -sI https://app.2s.42for.net                             # TLS works (content comes in phase 11)
az staticwebapp hostname list -g prod-2s-eusec-rg -n prod-2s-app-swa --query "[].{name:name, status:status}" -o table   # Ready
```

The first run binds the host name without TLS before the certificate exists. **If the certificate or the SNI binding fails, `api.2s.42for.net` stays without TLS** until you fix the cause and run `domains.bicep` again, or bind the certificate in the portal (above); check with the `curl.exe` below. A later run reads the current binding and keeps an existing SNI binding, so it doesn't switch TLS off.

## 8. AuthKit client id (and API key), third run

**By hand:**

1. In `parameters/prod.bicepparam` set `authKitClientId = '<client_…>'` and `authKitDomain = '<subdomain>.authkit.app'` (phase 5; `authKitCustomDomain` stays `false`).
2. Optional, invitation emails: store the WorkOS API key as the secret `authkit-api-key` and set `authKitApiKeyEnabled = true`. the key never goes on a command line (it would stay in the shell history and the process list). Either in the portal: **prod-2s-42fornet-kv → Objects → Secrets → Generate/Import**, name `authkit-api-key`, paste the `sk_…` value (you are Key Vault Administrator); or with Az PowerShell, which prompts for it:

   ```powershell
   Connect-AzAccount -Subscription prod-42fornet-sub   # once, if Az PowerShell isn't signed in
   Set-AzKeyVaultSecret -VaultName prod-2s-42fornet-kv -Name authkit-api-key `
     -SecretValue (Read-Host -AsSecureString -Prompt 'WorkOS API key (sk_…)') | Out-Null
   ```

3. Commit and push: `git commit -am "chore(platform): the WorkOS production client id (424-231)"`, `git push -u origin HEAD`.

**What-if:**

```powershell
az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect:** only a `Modify` of `prod-2s-api-fa/appsettings`: `+ Auth__AuthKit__ClientId` (and `+ Auth__AuthKit__ApiKey` with the Key Vault reference if enabled). **`KeyValues__Protection__Byok__ClientId` must stay**; if the what-if removes it, your checkout is missing the commit of phase 4.

**Run:**

```powershell
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
```

**Check:**

```powershell
az functionapp config appsettings list -g prod-2s-eusec-rg -n prod-2s-api-fa --query "[].name" -o tsv | Sort-Object
```

## 9. Sentry and PostHog [C14]

**By hand:**

- **Sentry** (EU): a project `2s-admin-ui`; note its **DSN** (phase 10). Add an **uptime monitor** on `https://api.2s.42for.net/api/v1/auth/configuration` (expects 200; it turns green after phase 11). Turn on **spike protection** for the organization.
- **Sentry** (EU): a project `2s-api` (.NET) for the API's errors. Put its DSN into `sentryDsn` of `parameters/prod.bicepparam`, commit it with the other parameter commits, and run `main.bicep` again as in phase 8 (what-if: only `+ Sentry__Dsn` in `prod-2s-api-fa/appsettings`); or do it later, as in "Adding the API's Sentry project".
- **PostHog** (EU cloud): the production project's **token** (`phc_…`); the host is `https://eu.i.posthog.com`.

## 10. GitHub environment `prod.42.Platform` [C15]

**Run:**

```powershell
gh auth login                                           # an admin of akobr/mono.me
./scripts/Set-GitHubEnvironment.ps1 -DeploymentClientId '<$deployment.ClientId>' -BaseAccountId '<user_01…>' `
  -SentryDsn '<dsn>' -PostHogProjectToken '<phc_…>'
```

**Check** in **Settings → Environments → prod.42.Platform**: required reviewer you, deployment branch `main` only, the variables of the cookbook's step 15 and the secret `AZURE_STATIC_WEB_APPS_API_TOKEN`.

The infrastructure is done. Steps 11–12 deploy the code.

**Merge the parameter commits into `main` now**: PR #183, or a pull request of the branch with the commits of phases 4 and 8. Phase 11 and every later run of `main.bicep` start from `main`; a `main` without those ids would remove the BYOK and AuthKit app settings at its next run (check with what-if: no `-` in `appsettings`).

## 11. The code (after 424-230 and 424-232 are merged) [C16]

From an up-to-date `main` (with the parameter commits) at the repository root:

```powershell
git switch main; git pull
```

**Deploy the admin UI (11.3) together with the API (11.1), or first**, whenever the API brings the [step-up](../Storyteller/authentication.md#rollout-of-the-step-up) for the first time: an admin UI from before it answers the step-up with a plain sign-in redirect, which keeps the old sign-in, so nobody gets through to secrets, roles or machines. If a client cannot satisfy it, `stepUpEnabled = 'false'` in `parameters/prod.bicepparam` and a run of `main.bicep` turn it off (what-if: only `Auth__StepUp__Enabled` in `prod-2s-api-fa/appsettings`: `+` while the setting is absent, `~` from `true` to `false` when production already sets `stepUpEnabled = 'true'`).

**Deploy the API (11.1) before the admin UI (11.3) and the [MCP server](runbook-mcp-server.md)** when it brings the setting **Only these machines get secrets** ([424-480](https://linear.app/424fun/issue/424-480), [the setting](../Storyteller/key-values.md#only-these-machines-get-secrets)) for the first time. With an API from before it, the new admin UI shows only the old rule, machines with a certificate, and reports what it could not save.

Each build-and-deploy below is **one script block** (`& { … }`): paste it whole. In it, a failing command (`$PSNativeCommandUseErrorActionPreference`, PowerShell 7.4+: a nonzero exit of `dotnet`, `npm` or `az` throws) stops the whole block, so an old or half-built output is never deployed. Lines pasted one by one would not stop: the console runs the next line after an error. A cleanup that can't delete an old output stops the block too; only a missing path is skipped.

### 11.1 The API

The workflow **Platform.Storyteller.Api.Functions** ([`.github/workflows/Platform.Storyteller.Api.Functions.yml`](../../../.github/workflows/Platform.Storyteller.Api.Functions.yml), [spec](specs/2026-12-06%20Deploy%20the%20Storyteller%20API%20from%20GitHub.md)) deploys the API. Every merge to `main` that changes the API or a project it builds on runs its unit tests, builds a Release package once per commit (the artifact `storyteller-api-functions-package-<commit>`, kept 30 days) and waits for your approval in `prod.42.Platform`. Then it deploys that package to `prod-2s-api-fa` as the deployment identity (`az functionapp deployment source config-zip`, One Deploy), checks it, and puts the build that ran before back when the deployment or the check fails ([Rolling back the API](#rolling-back-the-api)). It never runs `main.bicep` and never changes an app setting. The manual block at the end of this phase is the fallback for when GitHub can't.

**The check** ([`Test-ApiDeployment.ps1`](../../../src/Platform/Deployment/scripts/Test-ApiDeployment.ps1)), in this order, for up to 5 minutes and one more for the last: `GET v1/auth/configuration` answers `200` with `"Provider":"AuthKit"`; `GET v1/health/build` reports the commit just deployed; and a read-only machine of `42dotnet.deploy-check` reads a configuration whose Standard secret resolves. A broken Key Vault identity, as in [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit), fails there.

**In a new environment**, where no API, database or admin UI runs yet, the smoke configuration below can't exist before the first deployment: deploy the API the first time with the manual block at the end of this phase (checked with `curl.exe -s https://api.2s.42for.net/api/v1/auth/configuration` only), do 11.2 and 11.3, then set up the smoke check; from then on the workflow deploys. Production, which runs a build deployed by hand, only needs the smoke check before the workflow's first run.

#### Before the first run: the smoke check

The smoke configuration has a project of its own, `deploy-check`, in the platform's organization `42dotnet` (from DbCreator, 11.2). The check reads its secret with an API key, so the project must give its secrets to API-key machines, the default of a new project ([Only these machines get secrets](../Storyteller/key-values.md#only-these-machines-get-secrets)). The setting applies to every machine and view of its project: keep nothing else in `42dotnet.deploy-check`, so that nobody has a reason to limit it, and leave the policy of `42dotnet.main` as it is. As the Owner, with a sign-in of the last 10 minutes (the secret and the machine need a [recent sign-in](../../42for.net/cli/sform.md#sign-in); a refresh keeps the old time): sign out in the admin UI, run `sform account logout`, then `sform account`, approve the new code, and run the commands below within 10 minutes:

1. Create the project `deploy-check` in the organization `42dotnet` in the admin UI.
2. The policy, the secret, the configuration and the machine:

   ```powershell
   $project = '42dotnet.deploy-check'
   $view = 'default'
   sform story kv policy set --secrets-for any -p $project                       # secrets for every machine with the scope, in this project only
   sform story kv set deploy.check --protection standard -p $project -v $view    # asks for the value: any random text
   sform story set rst.storyteller-api -p $project -v $view
   '{ "secret": "@secret(deploy.check)" }' | Set-Content smoke.json
   sform story config set rst.storyteller-api -i smoke.json -p $project -v $view; Remove-Item smoke.json
   sform story config rst.storyteller-api -r -p $project -v $view                            # "secret" shows the value, not the expression
   sform account machine create -p $project -k ApiKey -r --scope secrets-read -a rst.storyteller-api   # prints the AccessKey once
   ```

   `@secret(…)` declines a public pair, so a pair turned public fails the check too, and the check refuses a property that is not bound this way: a literal would prove nothing about the vault. The machine reads `rst.storyteller-api` and what lies below it, and no key/value pair directly.
3. The key of the configuration and the machine's `AccessKey` into the environment (with the two values of phase 10, signed in to `az` and `gh` as there):

   ```powershell
   ./src/Platform/Deployment/scripts/Set-GitHubEnvironment.ps1 -DeploymentClientId '<$deployment.ClientId>' -BaseAccountId '<user_01…>' `
     -SmokeKey '@42dotnet.deploy-check.default.rst.storyteller-api' -SmokeApiKey (Read-Host -AsSecureString 'AccessKey') `
     -SentryOrganization '<the Sentry organization slug>'
   ```

   Or by hand: `gh variable set STORYTELLER_SMOKE_KEY --repo akobr/mono.me --env prod.42.Platform --body '@42dotnet.deploy-check.default.rst.storyteller-api'` and `gh secret set STORYTELLER_SMOKE_API_KEY --repo akobr/mono.me --env prod.42.Platform` (it asks for the value). `STORYTELLER_SMOKE_PROPERTY` (the property of the secret, `secret` when unset) and `SENTRY_ORGANIZATION` (a link to the build's Sentry release in the run's summary) are optional. Without the key or the secret, the `deploy` job stops before it deploys anything.

#### The first run

The merge of 424-395 starts the first run itself (it changes the API and adds the workflow): its `deploy` job waits for your approval in `prod.42.Platform`. Set up the smoke check above first, then **approve** that job; with the environment incomplete, it stops before it deploys anything. Start the workflow by hand (**Actions → Platform.Storyteller.Api.Functions → Run workflow** on `main`, `ref` empty) only when that run was rejected or failed. **Check** that the job is green, that its summary names the commit, and:

```powershell
curl.exe -s https://api.2s.42for.net/api/v1/health/build   # {"Commit":"<the commit>","BuiltAt":"…","Release":"42.Platform.Storyteller.Api.Functions@…"}
```

The first run can't roll back: the build it replaces predates `v1/health/build`, so no previous commit is known (its summary says so). If its check fails, put that build back by hand ([Rolling back the API](#rolling-back-the-api), a build from before 424-395).

From then on, every merge to `main` that changes the API waits for your approval. Deployments queue one at a time, and **the one that waits for your approval holds the queue**: a newer run shows as *pending* and can't be approved yet. **Reject the older run, then approve the newest**; otherwise the older commit is deployed first. Only the last run to arrive stays pending, the others show as cancelled. When that was a run with slower tests and not the newest commit, reject it and run the workflow by hand with an empty `ref`. A commit older than the one that runs is refused after the approval, unless you gave it as `ref`. A wait of weeks can outlive the package (30 days): the job then stops before it deploys; start a new run. If `Deploy` fails with `AuthorizationFailed`, the deployment identity lacks Website Contributor on `prod-2s-api-fa` (phase 4's what-if); the CLI's slow start (about 50 s, while it tries to read the plan, where the identity has no role) is expected.

**A rollback drill**, once, after a second deployment by the workflow (so the build that runs reports its commit and has a package): note the value of `STORYTELLER_SMOKE_PROPERTY` if it is set (`gh variable get STORYTELLER_SMOKE_PROPERTY --repo akobr/mono.me --env prod.42.Platform`), then set it to a property that doesn't exist (`gh variable set STORYTELLER_SMOKE_PROPERTY --repo akobr/mono.me --env prod.42.Platform --body missing`), merge a change of the API (or run the workflow with `ref` of another commit of 424-395 or later), approve, and watch the check fail on the smoke read, the previous package go back, and its check fail the same way; the summary shows both. Then set the noted value again or, if there was none, `gh variable delete STORYTELLER_SMOKE_PROPERTY --repo akobr/mono.me --env prod.42.Platform`, and run the workflow again.

#### By hand, when GitHub can't

```powershell
& {
  $ErrorActionPreference = 'Stop'
  $PSNativeCommandUseErrorActionPreference = $true
  foreach ($path in '.publish/api', '.publish/api.zip') {
    if (Test-Path $path) { Remove-Item $path -Recurse -Force }
  }

  # Release only: a Debug build (DEV_AUTH) refuses to start on the Function App.
  dotnet publish src/Platform/Storyteller/Api.Functions/src -c Release -o .publish/api
  # The time of the build for GET v1/health/build (the commit is compiled in).
  @{ Commit = (git rev-parse HEAD); BuiltAt = [DateTimeOffset]::UtcNow.ToString('o') } | ConvertTo-Json |
    Set-Content .publish/api/build.json -Encoding utf8NoBOM
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [System.IO.Compression.ZipFile]::CreateFromDirectory("$PWD/.publish/api", "$PWD/.publish/api.zip")
  az functionapp deployment source config-zip -g prod-2s-eusec-rg -n prod-2s-api-fa --src .publish/api.zip
}
```

**Check** (the workflow's check, from a clean checkout of the commit you deployed):

```powershell
./src/Platform/Deployment/scripts/Test-ApiDeployment.ps1 -BaseUrl https://api.2s.42for.net/api -ExpectedCommit (git rev-parse HEAD) `
  -SmokeKey '@42dotnet.deploy-check.default.rst.storyteller-api' -SmokeApiKey (Read-Host -AsSecureString 'AccessKey of the smoke machine')
```

Add `-SmokeProperty` when the environment sets `STORYTELLER_SMOKE_PROPERTY`: the script doesn't read GitHub's variables.

### 11.2 The database (DbCreator, once)

Creates `42.Platform.2S` (autoscale up to 1000 RU/s), the containers `core` and `organizations`, and the organization `42dotnet` with you as its owner, then seeds the built-in data set `core` (the platform's own annotations of `42dotnet`) through the services of the API ([data sets](../Storyteller/data-sets.md)).

```powershell
& {
  $ErrorActionPreference = 'Stop'
  $PSNativeCommandUseErrorActionPreference = $true
  try {
    $env:CosmosDb__Connection = az keyvault secret show --vault-name prod-2s-42fornet-kv --name cosmos-connection --query value -o tsv
    $env:CosmosDb__ShouldAcceptAnyCertificate = 'false'    # app.config.json accepts any certificate (the local emulator's)
    $env:baseAccount__id = '<user_01…>'                    # your WorkOS production user id (phase 5)
    $env:stagingSeed__enabled = 'false'                    # never true here: it seeds the staging test accounts
    dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release
  }
  finally {
    Remove-Item Env:CosmosDb__Connection, Env:CosmosDb__ShouldAcceptAnyCertificate, Env:baseAccount__id, Env:stagingSeed__enabled `
      -ErrorAction SilentlyContinue
  }
}
```

**Check:**

```powershell
az cosmosdb sql container list -g prod-2s-eusec-rg -a prod-2s-42fornet-cdb -d 42.Platform.2S --query "[].name" -o tsv   # core, organizations
```

**Then cap the account** at the free tier, now that the containers exist (a capped account refuses containers without explicit throughput, so the limit couldn't be on before): set `cosmosTotalThroughputLimit = 1000` in `src/Platform/Deployment/parameters/prod.bicepparam`, commit it to `main` through a pull request, and run `main.bicep` (with the two `PLATFORM_OWNER_*` variables of phase 0):

```powershell
Push-Location src/Platform/Deployment
az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam `
  --exclude-change-types NoChange Ignore      # only: Modify prod-2s-42fornet-cdb, capacity.totalThroughputLimit -1 => 1000
```

When the what-if shows only that change:

```powershell
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
Pop-Location
az cosmosdb show -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb --query capacity.totalThroughputLimit   # 1000
```

A later schema change that adds a container needs the limit back at `-1` for the run of DbCreator.

### 11.3 The admin UI

```powershell
& {
  $ErrorActionPreference = 'Stop'
  $PSNativeCommandUseErrorActionPreference = $true
  Push-Location src/Platform/Storyteller/sdk.typescript/src
  try { npm ci; npm run build } finally { Pop-Location }

  Push-Location src/Platform/ui.admin/src
  try {
    if (Test-Path dist) { Remove-Item dist -Recurse -Force }
    npm ci
    npm run build

    # Removed again by the finally below.
    $env:API_BASE_URL = 'https://api.2s.42for.net/api'
    Remove-Item Env:AUTH_API_HOSTNAME -ErrorAction SilentlyContinue   # a value left in the session would win over the switch
    $env:AUTH_LOCAL_STORAGE_SESSION = 'true'                # no custom AuthKit domain yet; with it: $env:AUTH_API_HOSTNAME = 'auth.42for.net'
    $env:ENVIRONMENT_NAME = 'production'
    $env:SENTRY_DSN = '<dsn>'
    $env:POSTHOG_PROJECT_TOKEN = '<phc_…>'
    $env:POSTHOG_HOST = 'https://eu.i.posthog.com'
    $env:RELEASE = git rev-parse HEAD
    node build/write-environment-config.ts
    if (Select-String -Path dist/staticwebapp.config.json -Pattern '__(API_ORIGIN|AUTH_HOSTNAME|SENTRY_ORIGIN|POSTHOG_ORIGIN|TELEMETRY_ORIGINS)__') {
      throw 'dist/staticwebapp.config.json still has CSP placeholders.'
    }

    # The SWA CLI reads the token from SWA_CLI_DEPLOYMENT_TOKEN, so it is never a command-line argument.
    $env:SWA_CLI_DEPLOYMENT_TOKEN = az staticwebapp secrets list -g prod-2s-eusec-rg -n prod-2s-app-swa --query properties.apiKey -o tsv
    if (-not $env:SWA_CLI_DEPLOYMENT_TOKEN) { throw 'The Static Web App returned no deployment token.' }
    npx @azure/static-web-apps-cli deploy ./dist --env production
  }
  finally {
    Remove-Item Env:API_BASE_URL, Env:AUTH_API_HOSTNAME, Env:AUTH_LOCAL_STORAGE_SESSION, Env:ENVIRONMENT_NAME, Env:SENTRY_DSN, Env:POSTHOG_PROJECT_TOKEN, `
      Env:POSTHOG_HOST, Env:RELEASE, Env:SWA_CLI_DEPLOYMENT_TOKEN -ErrorAction SilentlyContinue
    Pop-Location
  }
}
```

## 12. Verify [C17]

```powershell
curl.exe -s https://api.2s.42for.net/api/v1/auth/configuration          # 200, "Provider":"AuthKit", "AuthKitDomain":"https://<subdomain>.authkit.app", "StepUp":{"Enabled":true,"MaxAge":600}
curl.exe -sI http://api.2s.42for.net/api/v1/auth/configuration         # a redirect to https
curl.exe -sI -X OPTIONS -H "Origin: https://app.2s.42for.net" -H "Access-Control-Request-Method: GET" `
  https://api.2s.42for.net/api/v1/auth/configuration                    # Access-Control-Allow-Origin: https://app.2s.42for.net
az storage account show -n prod2s42fornetsa --query allowSharedKeyAccess # false
az lock list -g prod-2s-eusec-rg -o table                               # the account and the vault
```

**By hand:**

- Open `https://app.2s.42for.net` and sign in with your production account: the organization `42dotnet` is listed.
- Create a **test** organization and project (never a customer's), and a Standard secret: **Settings → Secrets** shows the project's key, and `az keyvault key list --vault-name prod-2s-42fornet-kv --query "[].name" -o tsv` lists a `kek-…` key. An HSM secret in the same project gets a second key, `hsm-…` ([A key of its own for the HSM level](#a-key-of-its-own-for-the-hsm-level), step 3).
- **Settings → Machines**: enabling `Certificate` answers `400` "… is turned off in this deployment."
- **The step-up**: more than 10 minutes after you signed in, reveal the test secret. The UI asks you to **Confirm it's you**, signs you in again (with the second factor once MFA is required) and shows the value. `sform story kv get <key> --reveal` with a session older than 10 minutes ends with `44` and `StepUpRequired`, and its hint says how to sign in again.
- **MFA**, once it is required (phase 5): a sign-in with Magic Auth asks for the second factor.
- Application Insights (`prod-2s-api-appi`), **Logs**: `requests | where name == "KeyValueProtectionTimer" | summarize runs = sum(itemCount), failed = sumif(itemCount, success == false) by bin(timestamp, 1h)` shows a run every hour and none failed. The run succeeds even when the maintenance of a project fails, which `union traces, exceptions | where severityLevel >= 2 and tostring(customDimensions.CategoryName) endswith "CosmosKeyValueMaintenanceService"` shows: it finds nothing. Look over a whole day: the keys are checked only once a day. A failed check comes back the next day, and every hour only for a key that has to be created or replaced and for a re-wrap that can't finish. The [sampling](../Storyteller/telemetry.md) doesn't hide it: each run starts an instance of its own, which sends everything for its first 2 minutes. Only the daily cap can. An error, not a warning, is also an event in Sentry (`timer KeyValueProtectionTimer`).
- Sentry: the uptime monitor is green.
- WorkOS dashboard, as an Admin, Production and Staging: user impersonation is off, the members and their roles are the named ones, and each member has MFA. If SSO stands in for it, check that the identity provider enforces MFA; SSO alone does not count. Record the date, the reviewer and the result in the ISO 27001 supplier notes ([decisions](decisions.md#who-can-sign-in-as-a-user-the-workos-trust-boundary)). Don't turn impersonation on to try the refusal: the API's tests cover it.
- Application Insights, **Logs → traces**: `traces | where message startswith "An AuthKit user token of" or message startswith "The user name of the elevated account"` finds nothing you can't explain: refused impersonation tokens, and changed user names of Administrators and Owners ([Changed user names](../Storyteller/authentication.md#changed-user-names)).
- Sentry, once `sentryDsn` is set: the check of [error reporting](../Storyteller/error-reporting.md#check-it-in-production) gives one event in `2s-api`.
- **A day later**, Cost Management: Cosmos DB at 0.

Then tick the acceptance criteria of [424-231](https://linear.app/424fun/issue/424-231/create-the-production-environment-of-the-2s-platform-in-azure).

## Rolling back the API

**Automatically.** When the deployment or the check of phase 11.1 fails, the workflow deploys the package of the build that ran before (the commit that `v1/health/build` reported before the deployment), checks it the same way, and fails the run either way. The run's summary shows both checks and the decision. When the deployment itself failed, it first waits (up to 10 minutes) until Azure has ended it, as the CLI can give up on a deployment that goes on. It can't put a build back when the build before reported no commit (it predates 424-395, or it didn't answer), when the build before is the same commit (a redeployment), when that commit's package has expired (after 30 days) or was never built by the workflow (a build deployed by hand), or when GitHub could not be asked for it: the summary then says what to do.

**By hand**, to an earlier commit of `main` from 424-395 on (the check needs `v1/health/build`; the workflow refuses an older commit before it builds anything):

```powershell
curl.exe -s https://api.2s.42for.net/api/v1/health/build                     # what runs now
git log --oneline origin/main -- src/Platform/Storyteller src/Libraries/Platform/Storyteller   # the candidates
gh workflow run Platform.Storyteller.Api.Functions.yml --repo akobr/mono.me --ref main -f ref=<commit>
```

Then approve the `deploy` job (**Actions → Platform.Storyteller.Api.Functions**). A commit whose package still has 2 days of its 30 left is deployed as it is, without its tests and build; another one is tested and built again from its source first. The input must be a commit of `main`: a branch, a tag or a commit of another branch stops the run before anything is built.

A rollback changes the code only. Before you go back past a change, check what it needs:

- **The app settings** belong to `main.bicep` and stay: the older build ignores a setting it doesn't know, and misses one it needs that the template no longer sets. An unknown value of a setting it does know can stop its start (the write consents below).
- **The API's own configuration**: a build from before 424-449 refuses `OwnConfiguration__Enabled=true` on Azure, and the exhibition's pins without a project: its start stops. Before such a rollback set `ownConfigurationEnabled = false` and all three exhibition parameters, and run `main.bicep` ([The API's own configuration](#the-apis-own-configuration), "Turning it off").
- **The keys of the HSM level**: a build from before 424-597 looks for them under the prefix `kek-`, unless the app setting `KeyValues__Protection__Hsm__KeyNamePrefix` = `hsm-` is there. With it, the older build keeps using the `hsm-` keys, and nothing changes. Without it, the HSM level finds the project's software key again and moves its secrets back to it. So the setting stays, and `main.bicep` is never run from a checkout that doesn't have it. The older build doesn't check the type of the key ([A key of its own for the HSM level](#a-key-of-its-own-for-the-hsm-level)).
- **The MCP server**: a build from before 424-302 ignores the client lists of the token exchange; turn the exchange off first (`mcpEnabled = false`, [runbook of the MCP server](runbook-mcp-server.md#10-rolling-back), "The API rolled back past 424-302").
- **The write consents**: a build from before 424-335 doesn't know the restriction `ReadOnlyWithoutConsent`, and its start stops with it. While `mcpUntrustedClientRestrictions` names it, set the parameter back to `['ReadOnly', 'NoSecretReveal']` and run `main.bicep` before the rollback ([runbook of the MCP server](runbook-mcp-server.md#let-people-allow-an-app-to-write), "Turning it off"). The workflow's automatic rollback changes no app setting either, so switch the consents on only after a green deployment of a build that knows them. The older build also can't read the [access audit](../Storyteller/access-audit.md) records of a consent (`WriteConsentGiven`, `WriteConsentRevoked`): a page of the trail with one fails until the next upgrade.
- **Which machines get secrets**: a build from before 424-480 knows only `RequireMtlsForSecretDelivery`. Where **Only these machines get secrets** has a box ticked, whichever it is, it gives the secrets to machines with a certificate and to no other machine. Production offers no certificates, so nothing opens by that, but federated machines get no secrets while it runs. In a project that never stored a key/value policy, no machine in production gets any. The smoke check still passes, because its project stored `--secrets-for any`.
  - **It loses the ticked boxes.** Every write of the project's access point drops them: a member, the project settings, a policy, and the build's own daily check of the project's keys. So within a day they are gone, although nobody changed anything, and after the next upgrade the project is limited to machines with a certificate.
  - **It stores the old limit** when a project without a stored policy gets its first secret meanwhile. After the next upgrade that project is limited to machines with a certificate too, although nobody chose it.
  - **It does not stop an AI assistant** that an Administrator uses through a [trusted client](runbook-mcp-server.md#trust-a-client) from opening the secrets of a project to every machine.
  - **Before the rollback**, note the projects with a limit and their boxes (`sform story kv policy -p <organization>.<project>`). Afterwards they are only in the audits: in `SecretDeliveryKinds` of the project's last `KeyValuePolicyChanged` record from before the rollback ([access audit](../Storyteller/access-audit.md)), or as `machines=…` in `sform story kv audit --operation policychange -p <organization>.<project>`.
  - **After the next upgrade**, set the boxes again: `sform story kv policy set --secrets-for federated -p <organization>.<project>`, or `certificate,federated` for both. For a project that got its first secret meanwhile, use `--secrets-for any`.
- **Deleted organizations, projects and views**: a build from before 424-390 knows no deletion. While it runs, every deleted target is open again to its members and machines, also one whose purge is half done, and no purge runs.
  - **It undoes the deletion for good.** Every write of a deleted target's access point (a member, the project settings, a policy, the build's own daily check of the project's keys) drops the stamp, the tombstones of its deleted views, and the `CreatedAt` and `Instance` that a project created again under a purged name needs. After the next upgrade the purge finds no stamp and closes the job as `Restored`, also one that was `Purging`.
  - **Before the rollback**, list the open jobs ([Operating the purge](#operating-the-purge)) and let a `Purging` or `Failed` one finish: both have removed part of their target already. A `Failed` one goes on only once the cause in its `LastError` is fixed. With open deletions, prefer a fix forward. Tell the Owners to delete nothing meanwhile: the older build has no route for it.
  - **After the next upgrade**, compare the jobs that became `Restored` with the `AccessPointDeleted` and `ViewDeleted` records of the [access audit](../Storyteller/access-audit.md), and have the targets that nobody restored deleted again.
- **The types, the plans and the features turned off** ([424-458](https://linear.app/424fun/issue/424-458)): a build from before it doesn't know them.
  - **It drops the type of an organization.** It reads the organization and its Owner's account without the new fields and writes them back so: the organization loses `Type`, `TypeChangedAt`, `PersonalAccountId` and `Plan` when a member of it changes or a project is added, the account loses `PersonalOrganization` when one of its memberships changes. An older `2sInitDb` does the same, so seed nothing meanwhile. A personal organization is then commercial, and its Owner could create a second personal one. While the older build runs, the access audit of an organization whose type was changed can't be read, because the build doesn't know the record `OrganizationTypeChanged`.
  - **Before the rollback**, note the personal organizations and their accounts, in the Data Explorer of the container `core`:

    ```sql
    SELECT c.Key, c.PersonalAccountId FROM c WHERE c.PartitionKey = 'access' AND c.Type = 'Personal'
    ```

    After an automatic rollback, run it at once. It misses the organizations that the older build has written since. The records of the access audit in the same container still name these, whatever build runs, until they expire (`AccessAudit:RetentionDays`, two years by default; for older ones only a note or a restored backup from before the rollback helps). The last record of an organization counts, and its `Target` is the account:

    ```sql
    SELECT c.Organization, c.Action, c.Detail, c.NewValue, c.Target FROM c WHERE c.PartitionKey = 'access'
    AND NOT IS_DEFINED(c.Project) AND c.Action IN ('AccessPointCreated', 'OrganizationTypeChanged') ORDER BY c.id
    ```
  - **Were the plans on?** Set `plansEnabled = false` before the next upgrade and run `main.bicep` (in a hurry the app setting `Plans__Enabled` = `false`); the older build ignores it. Otherwise the upgraded build takes an organization that lost its type for a commercial one without a plan: it refuses new federated machines at once (`409`), and the existing ones get `403` once 60 days (`plansGraceDays`) have passed since `plansIntroducedAt` and since the last change of the definitions or of the organization's plan. When those days are over already, that is from the first request on. Upgrade, put the types back, then turn the plans on again with a new day, as after every pause ([turning the plans on](#turning-the-plans-on)).
  - **After the next upgrade**, run `2sInitDb organization type <organization> Personal --account '<user_01…>'` for each of them, also for those that still say `Personal` ([the type of an organization](#the-type-of-an-organization)). It puts the type back, and names the organization on its account again when only the account lost it. The [access audit](../Storyteller/access-audit.md) also says which were personal: the record of the creation names the type, and `OrganizationTypeChanged` each change. The last known plan comes back by itself. After a rollback to a build from before 424-390, which also drops `CreatedAt`, a plan that was assigned to an earlier organization of the same name counts again: look at `usg.<organization>.storyteller` if you ever deleted one.
  - **It turns features on again.** It ignores the section `Availability`, `KeyValues__DisabledProtections__<n>` and `Plans__*`, so while it runs every secret level is on and no plan decides. It still obeys `MachineAuth__DisabledCredentialKinds__<n>`.
- **The stored data**: a build older than a change of the stored data (such as the shared `organizations` container of 424-230) can't read it.

**A build from before 424-395**, or **when GitHub can't**: `git switch --detach <commit>`, the manual block of phase 11.1, then `git switch main` and the check from there (a commit before 424-395 has no `Test-ApiDeployment.ps1`), with `-ExpectedCommit (git rev-parse <commit>)` (it takes the full commit only), or with `-SkipBuildCheck` instead for a build from before 424-395, which can't report its commit: the check then reads the configuration endpoint and the smoke configuration only. The workflow can't roll back to such a build later either (it reports no commit).

## The credit period (until 7 December 2026)

While the free account's credit lasted, `parameters/prod.bicepparam` raised three settings, to use the credit and to see what the platform costs: `budgetAmount = 50`, `functionAlwaysReadyInstances = 1` (one always-ready instance of the API's HTTP functions: no cold starts, billed all the time, and no free grants of Flex Consumption while it is on) and `logDailyCapGb = '1'`. Each goes back without a rebuild, and since 7 December they are back at `5`, `0` and `'0.15'`.

**On 7 December**: set `budgetAmount = 5`, `functionAlwaysReadyInstances = 0`, `logDailyCapGb = '0.15'`; commit through a pull request; what-if (expect `Modify` of the budget's amount, the site's `alwaysReady`, and the workspace's `dailyQuotaGb`, nothing else); create. Also switch off the paid services below (`enabled = false`), remove the Azure Load Testing resource of [424-244](https://linear.app/424fun/issue/424-244/load-test-the-production-api-with-azure-load-testing-during-the-credit) if it exists, and check Cost Management for the month. The load test of the period has its own cleanup, `Remove-LoadTestResources.ps1`: its machines, key/value pairs and vault secrets, the role assignments of its identity and the resource `prod-2s-api-lt` ([load-tests](../../../src/Platform/Deployment/load-tests/README.md#cleanup-by-7-december)); its results are in [load-test-results-2026-12.md](load-test-results-2026-12.md).

### The log volume and its cap

`prod-2s-log` takes 0.15 GB a day (`logDailyCapGb`) and drops the rest until the cap resets, errors included. What the API sends and at which levels is in [telemetry](../Storyteller/telemetry.md). In the workspace's **Logs**:

```kusto
// What the API sends, and how much of it per invocation.
let window = 1d;
let invocations = toscalar(AppRequests | where TimeGenerated > ago(window) | summarize sum(ItemCount));
union withsource = Table AppRequests, AppDependencies, AppTraces, AppExceptions, AppMetrics, AppPerformanceCounters
| where TimeGenerated > ago(window)
| summarize Rows = count(), MB = round(sum(_BilledSize) / 1e6, 2) by Table
| extend KBPerInvocation = round(MB * 1000 / invocations, 2)
| order by MB desc
```

```kusto
// Everything in the workspace against the cap of 0.15 GB, by day of the cap. Its reset hour (UTC) is in
// az monitor log-analytics workspace show -g prod-2s-eusec-rg -n prod-2s-log --query workspaceCapping.quotaNextResetTime
let resetHour = 10;
Usage
| where TimeGenerated > ago(8d) and IsBillable
| summarize GB = round(sum(Quantity) / 1000, 3) by CapDay = bin(datetime_add('hour', -resetHour, StartTime), 1d) // , DataType: by table
| order by CapDay desc
```

The API at rest takes about 24 MB a day, and a request under load about 1.7 KB. So the cap holds **about 75,000 requests a day in bursts** like the load test's. **Spread evenly over the day it holds fewer, about 35,000 to 50,000**: the budget of 1 dependency a second is per instance. Steady traffic fills it from about half a request a second, and an instance then sends up to 0.09 GB of dependencies a day; in a burst, many more requests share it. (The load test estimated 30,000 before 424-400, from bursts alone.) All of this is calculated from rows of December 2026 ([the volume](../Storyteller/telemetry.md#the-volume)). Beyond that, sample the requests or raise `logDailyCapGb`: 0.15 GB a day is 4.5 of the 5 GB a month that are free.

**A day after a deployment that changes the telemetry**, run the first query again and compare its column `MB` with the row "At rest" of [the volume](../Storyteller/telemetry.md#the-volume), without the MCP server's console: about 21 MB in all. `KBPerInvocation` means something only under load. At rest it is about 20, because the metrics and counters come without any request. This finds a library or a category that came back:

```kusto
AppTraces
| where TimeGenerated > ago(1d)
| summarize Rows = count(), MB = round(sum(_BilledSize) / 1e6, 2) by Category = coalesce(tostring(Properties.CategoryName), tostring(Properties.Category)), SeverityLevel
| order by MB desc
```

### The paid services (424-245)

Four services that cost money but may be worth keeping are tried during the credit period ([424-245](https://linear.app/424fun/issue/424-245/try-paid-monitoring-and-security-services-during-the-azure-credit), [spec](specs/2026-12-05%20Paid%20Monitoring%20and%20Security%20Services%20for%20the%20Credit%20Period.md)). They are not in `main.bicep` but in `trial.bicep`, deployed as the **deployment stack** `prod-2s-trial`: the same command turns them on and off, and the stack deletes what a run no longer declares. A plain `az deployment sub create` of `trial.bicep` would leave a switched-off service in place, so never run it that way.

| Service | What | List price (Sweden Central) |
| --- | --- | --- |
| Availability test | `prod-2s-api-availability` on `prod-2s-api-appi`: `GET https://api.2s.42for.net/api/v1/auth/configuration` expects `200` and a certificate valid for 7 more days, every 5 minutes from West Europe, North Europe and East US | 0.000645 USD a run: about 16.70 USD a month |
| Defender for Cloud | the plans Key Vault, Storage (without malware scanning), App Service and Cosmos DB of `prod-42fornet-sub` | free for the first 30 days of each plan, then about 0.25 (Key Vault) + 9.80 (Storage) + 8.75 (Cosmos DB at 1000 RU/s) USD a month, and 14.60 USD per App Service instance, which a Flex Consumption app probably isn't |
| Diagnostic logs | `trial-log-analytics` on the vault (`AuditEvent`), the Cosmos DB account (`DataPlaneRequests`) and the storage account's blob and queue services, into `prod-2s-log` | 2.99 USD per GB above the free 5 GB a month; the daily cap bounds it (1 GB now, 0.15 GB after the period) |
| Alerts | the action group `prod-2s-owner-ag` (emails the owner) and 7 metric alert rules: availability (2 locations failing), API `500`/`502`/`503`/`504` and failed requests (> 5 in 15 minutes) from Application Insights, Cosmos DB `429`, Key Vault `429`, `5xx` and `403` | 0.10 USD per monitored time series a month, the first 10 free: about 10 series (one per dimension value), 0 to 0.20 USD |

Each has its switch in `parameters/prod.trial.bicepparam` (`availabilityTestEnabled`, `defenderEnabled`, `keyVaultAuditLogsEnabled`, `cosmosRequestLogsEnabled`, `storageLogsEnabled`, `alertsEnabled`), and `enabled` is the master switch over all of them.

**Turning them on.** From `src/Platform/Deployment`, Azure CLI 2.61 or newer:

```powershell
$env:PLATFORM_OWNER_EMAIL = '<owner email>'   # the receiver of the alerts

az deployment sub what-if --name prod-2s-trial --location swedencentral `
  --template-file trial.bicep --parameters parameters/prod.trial.bicepparam --exclude-change-types NoChange Ignore
az stack sub create --name prod-2s-trial --location swedencentral `
  --template-file trial.bicep --parameters parameters/prod.trial.bicepparam `
  --action-on-unmanage deleteResources --deny-settings-mode none --yes
```

The what-if previews the template as a plain deployment: what is created and changed, not what the stack deletes. Expect `Create` of the web test, 4 diagnostic settings, the action group and 7 alert rules, and `Create` or `Modify` (`pricingTier` → `Standard`) of the 4 pricings; nothing of the platform's resources. If ARM answers `MissingSubscriptionRegistration` for `Microsoft.Security`, run `az provider register --namespace Microsoft.Security --wait` (or `scripts/Initialize-Subscription.ps1`, which now registers it) and run the stack again. The action group sends an email "You've been added to an Azure Monitor action group" right away.

**Where to look.**

- **Availability**: `prod-2s-api-appi` → **Availability**, and in **Logs**:

  ```kusto
  AppAvailabilityResults
  | where TimeGenerated > ago(2d)
  | summarize runs = count(), availability = round(100.0 * countif(Success) / count(), 2), p50 = percentile(DurationMs, 50), p95 = percentile(DurationMs, 95), max = max(DurationMs) by Location
  ```

  A run every 100 seconds on average keeps the API warm, so with no always-ready instance the test hides most of the cold starts users would see.
- **Defender for Cloud**: **Environment settings → prod-42fornet-sub → Defender plans** (each plan's resource count: App Service probably shows 0 for the Flex Consumption app), **Recommendations**, **Security alerts**.
- **Logs** (`prod-2s-log` → **Logs**):

  ```kusto
  // The vault's audit trail: who used which secret or key.
  AzureDiagnostics
  | where ResourceProvider == "MICROSOFT.KEYVAULT" and Category == "AuditEvent"
  | summarize count() by OperationName, ResultSignature, CallerIPAddress

  // Cosmos DB: the real request charge per operation.
  CDBDataPlaneRequests
  | summarize requests = count(), totalRU = sum(RequestCharge), avgRU = avg(RequestCharge), maxRU = max(RequestCharge) by OperationName, CollectionName, StatusCode
  | order by totalRU desc

  // Storage: what the API's host does with its blobs and queues.
  union StorageBlobLogs, StorageQueueLogs
  | summarize count() by Type, OperationName, StatusText, AuthenticationType

  // The volume of each log, for its cost.
  Usage
  | where TimeGenerated > ago(7d) and IsBillable
  | where DataType in ("AzureDiagnostics", "CDBDataPlaneRequests", "StorageBlobLogs", "StorageQueueLogs", "AppAvailabilityResults")
  | summarize GB = round(sum(Quantity) / 1024, 3) by DataType
  ```

- **Alerts**: **Monitor → Alerts** (`prod-2s-eusec-rg`): what fired and how often; the emails.
- **Cost**: **Cost Management → Cost analysis**, the period, filter `product=2s-platform`, group by **Meter**: `Standard Web Test Execution`, the `Microsoft Defender for …` meters (0 during the trial; charged to the protected resources), `Analytics Logs Data Ingestion`, `Alerts Metric Monitored`. The trial's own resources also carry the tag `trial: credit-period`. The share of each log is the `Usage` query above.

Write the results into 424-245 (or a table here): per service what it showed, the measured cost, and keep or switch back.

**The Cosmos DB request logs, only for an investigation.** `CDBDataPlaneRequests` has a row for every operation, about 1.7 KB per API request under load: as much as all of the API's own telemetry. So they are off (`cosmosRequestLogsEnabled = false`). To see the real request charges for a while: set `cosmosRequestLogsEnabled = true` (and `enabled = true`, if it isn't) in `parameters/prod.trial.bicepparam`, run the `az stack sub create` above, look with the query above, then set the values back and run the stack again. `enabled = true` switches on every service whose own switch is `true`, so leave `defenderEnabled = false`: the Defender trial is over, and its plans would come back and cost money. Check that they are off with `az monitor diagnostic-settings list --resource "$(az cosmosdb show -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb --query id -o tsv)" --query "[].logs[].enabled"`: an empty list or only `false`, because Azure does not list a setting whose logs are all off. (The last row of `CDBDataPlaneRequests` proves nothing while nobody calls the API.)

**Turning them off** (7 December, or any service sooner): in `parameters/prod.trial.bicepparam` set `enabled = false` (or one service's switch to `false`), commit through a pull request, and run the same `az stack sub create` command; `PLATFORM_OWNER_EMAIL` is needed only while the alerts stay on. The stack deletes the web test, the alert rules, the action group and the storage account's two diagnostic settings, and the template sets the four Defender plans to `Free` and disables the category of the vault's and the Cosmos DB account's settings. Those two stay in the stack: the delete locks `do-not-delete` of the vault and the account also protect their diagnostic settings, and the trial doesn't touch the locks. A disabled setting sends nothing, and Azure no longer lists it. Check:

```powershell
az stack sub show --name prod-2s-trial --query "resources[].id" -o tsv          # the 4 pricings and the 2 locked settings only
az security pricing list --query "value[?pricingTier=='Standard'].name" -o tsv    # none of KeyVaults, StorageAccounts, AppServices, CosmosDbs, CloudPosture
az monitor diagnostic-settings list --resource "$(az keyvault show -n prod-2s-42fornet-kv --query id -o tsv)" --query "[].logs[].enabled"   # [] or false
```

Defender's trial ran 30 days from the first run, so `defenderEnabled` alone stayed on after the credit period, for free, until 4 January 2027 (about 21:45 UTC). For its end, `enabled` and `defenderEnabled` are both `false`: run the stack once more before then.

**Defender CSPM** (the plan `CloudPosture`) is not in `trial.bicep`: it was switched on in the portal on 5 December 2026, and its trial ends at the same time. The stack leaves it on, so switch it off by hand; otherwise it costs 0.007 USD an hour, about 5.11 USD a month, per billable resource (list price; the storage account, and fractions for the Function App and the running Container Apps):

```powershell
az security pricing create -n CloudPosture --tier Free
```

`FoundationalCspm`, the free tier of the recommendations, and `Discovery` may stay in the list of `Standard` plans.

If ARM refuses a diagnostic setting with no enabled category, the run fails on `trial-log-analytics` of the vault or the account. Then: run the stack once more with `enabled = true` and only those two log switches `true` (every other service goes off), delete the two settings by hand with the locks lifted (`az lock delete --name do-not-delete -g prod-2s-eusec-rg --resource-type Microsoft.KeyVault/vaults --resource prod-2s-42fornet-kv`, the same with `Microsoft.DocumentDB/databaseAccounts` and `prod-2s-42fornet-cdb`, then `az monitor diagnostic-settings delete --name trial-log-analytics --resource <id>` for each), release the stack with `az stack sub delete --name prod-2s-trial --action-on-unmanage detachAll --yes`, set the Defender plans to Free by hand if they still are `Standard` (`az security pricing create -n <plan> --tier free`), and restore the locks with a run of `main.bicep` (what-if: `Create` of the two locks only).

**Keeping a service** for good means adding it to `main.bicep` (a follow-up issue), for example the vault's audit log as a diagnostic setting named `log-analytics` in `modules/keyvault.bicep`. A resource accepts only one setting that sends a category to the same workspace, so switch the trial's setting off first, then run `main.bicep` with its own; the gap is a few minutes. A kept alert rule or web test moves the same way: off in the trial, then on in `main.bicep`.

The stack can stay as it is after the trial (Free plans and disabled settings cost nothing). To drop it, release it, never delete with `deleteResources` (ARM can't delete a pricing): `az stack sub delete --name prod-2s-trial --action-on-unmanage detachAll --yes`.

## Adding the custom AuthKit domain (before the first customer)

Tracked in [424-247](https://linear.app/424fun/issue/424-247/add-the-custom-authkit-domain-auth42fornet-before-the-first-customer). Everyone signs in again once afterwards; no data changes.

1. WorkOS (production): **Domains → Configure AuthKit domain** `auth.42for.net`; create the records it shows in the zone `42for.net` (an `auth` CNAME and any verification record) and wait for **Verified**.
2. `parameters/prod.bicepparam`: `authKitDomain = 'auth.42for.net'`, `authKitCustomDomain = true`, and `mcpUntrustedClientRestrictions` with `'ReadOnly'` in place of `'ReadOnlyWithoutConsent'` if it names that (the template refuses the two together, [runbook of the MCP server](runbook-mcp-server.md#later-the-custom-authkit-domain)); commit through a pull request; what-if (expect `Auth__AuthKit__Issuer` and `Auth__AuthKit__AuthKitDomain` → `https://auth.42for.net`), then create.
3. The exhibition playground, only if it is deployed ([runbook](runbook-exhibition.md#later-changes-of-the-sign-in)): the same `authKitDomain` and `authKitCustomDomain` in `parameters/prod.exhibition.bicepparam`, in the pull request of step 2, and a run of `exhibition.bicep` right after `main.bicep`; what-if (expect `Director__Visitors__Issuer` → `https://auth.42for.net` on `prod-2sx-director-ca`, nothing else), then create. Between the two runs the Director refuses the tokens that the API accepts. Then run `scripts/Set-ExhibitionGitHubEnvironment.ps1` again, which sets the SPA's variables of the GitHub environment `prod.42.Platform.Exhibition` (`AUTH_API_HOSTNAME` `auth.42for.net`, `AUTH_LOCAL_STORAGE_SESSION` `false`), and deploy the SPA again with the workflow `Platform.Exhibition`.
4. The admin UI: `AUTH_API_HOSTNAME=auth.42for.net` and no `AUTH_LOCAL_STORAGE_SESSION` (phase 11.3, or the GitHub environment), then build and deploy it again.
5. Check: the discovery answers `"AuthKitDomain":"https://auth.42for.net"`, the sign-in goes through `auth.42for.net`, the browser's `localStorage` holds no AuthKit refresh token, and `sform` signs in.

## Enabling Multiple Applications in WorkOS

Before a second product signs users in. Tracked in [424-239](https://linear.app/424fun/issue/424-239/accept-only-the-2s-authkit-applications-audiences-in-the-api). Every application of a WorkOS environment issues its tokens with the same issuer and keys, and the one JWT template gives them all `aud` `https://2s.42for.net`. So from the moment a second application exists in production, its tokens would be accepted by the 2S API too, unless the API already accepts only the audiences of the 2S applications (`authKitAudiences`, the app settings `Auth__AuthKit__Audiences__<n>`; [Several WorkOS applications](../Storyteller/authentication.md#several-workos-applications)). This holds with or without the custom AuthKit domain. WorkOS doesn't document what `aud` an application's tokens carry, or what happens with the template's `aud`, so staging finds that out first.

**Decode a token without logging it.** Only the payload, in a local PowerShell, never on a website:

```powershell
function Read-JwtClaims([string]$Token) {
  $p = $Token.Split('.')[1].Replace('-', '+').Replace('_', '/'); $p += '=' * ((4 - $p.Length % 4) % 4)
  [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($p)) | ConvertFrom-Json | Select-Object iss, aud, client_id, sid, exp
}
Read-JwtClaims (Read-Host -Prompt 'access token')
```

The admin UI's token is the `Authorization` header of an API request (the browser's developer tools, Network). `sform`'s is in its token file when it runs with an empty `SFORM_HOME` folder and `SFORM_TOKEN_STORE=file`. Delete that folder afterwards.

**Run the local API as a Release build** for the checks of staging steps 1 and 9, for example `dotnet run --project src/Platform/Aspire.Host/src -c Release`. A Debug build (`DEV_AUTH`) decodes AuthKit tokens without checking them, so it ignores `Auth:AuthKit:Audience` and `Audiences` and serves any token ([authentication](../Storyteller/authentication.md#how-authkit-tokens-are-checked)). It is a Release build only if a token with one character changed in the middle of its last part (the signature) gets `401`.

**1. In WorkOS staging** (the local admin UI and API use it; write every result into 424-239):

1. Give the staging JWT template production's `"aud": "https://2s.42for.net"` (staging has no `aud` today), and set `Auth:AuthKit:Audience` of the local API to the same value. Sign in to the local admin UI and decode the token: `aud` is `https://2s.42for.net`.
2. Enable Multiple Applications (the dashboard's **Applications**; if it offers no second application, ask WorkOS support, as their changelog says) and create a second application, for example `Another product`, with a redirect URI on `localhost`.
3. Sign in again to the local admin UI, and with `sform account` against the local API (an empty `SFORM_HOME`, `SFORM_TOKEN_STORE=file`). Decode both tokens: `iss`, `aud` (one value or an array), `client_id`.
4. Sign in to the second application (for example with its redirect URI and the [AuthKit authorize URL](https://workos.com/docs/reference/authkit/authentication)) with the same user. Decode its token, and note whether WorkOS asked for the password again.
5. Wait for a refresh (the access token lives 5 minutes) and decode the 2S tokens again, also those of a session from before step 2.
6. Remove `aud` from the staging template. Sign in again to the local admin UI, with `sform`, and to the second application; decode all three tokens, and the 2S ones again after a refresh. Refresh the session from before step 2 too, and decode its 2S token.
7. With the template's `aud` back, get an MCP token for the staging resource indicator (`https://localhost:7180/mcp`, for example with the MCP Inspector): its `aud` must be the resource, not the template's ([424-287](https://linear.app/424fun/issue/424-287)).
8. **Decide:**
   - **The template:** it keeps `aud` only if the second application's token of step 4 does not carry `https://2s.42for.net`; otherwise it drops `aud` (step 6 shows the tokens without it).
   - **The 2S audiences:** the values the 2S tokens carry and the second application's do not, with the template as decided: from steps 3 and 5 if it keeps `aud`, from step 6 if it drops it.
   - **What each value is made of:** the token's own `client_id`, a fixed value (a URL), or something else. A value made of the client id differs per environment: production lists production's.
   - **Stop** if no value tells the applications apart, even without the template's `aud`: the API needs the `client_id` fallback first (424-239).
9. With the staging template as decided, set the local API's `Auth:AuthKit:Audiences:0` (and `:1`…) to the decided values (a Release build, above). Check that the local admin UI and `sform` sign in, also after a refresh. Then sign in to the second application again for a fresh token, check that its `exp` is still minutes away (access tokens live 5 minutes, so an older one would get `401` for its lifetime, not its audience), and send it to the local API: `401`. A 2S token sent right before it gets `200`, so the API is up and checks tokens.

**2. In production, before the second application exists.** The list carries the old audience next to the new one while WorkOS switches, so nobody gets `401`. The old audience leaves the list before another application can carry it:

1. The running API reads `Auth__AuthKit__Audiences` (424-239 is deployed; phase 11.1 publishes it from an up-to-date `main`).
2. `parameters/prod.bicepparam`: `authKitAudiences = [ '<production 2S audience>', 'https://2s.42for.net' ]`, where the first entry is production's value of the kind staging found: production's client id (`authKitClientId`, the `ClientId` of `GET v1/auth/configuration`) if the 2S `aud` was the client id, the same fixed value if it was one. Never copy a staging client id. `authKitAudience` stays (for a rollback). Commit through a pull request; what-if: only a `Modify` of `prod-2s-api-fa/appsettings`, `+ Auth__AuthKit__Audiences__0` and `__1`, nothing removed. Create. The 2S tokens of today still pass, through the second entry.
3. WorkOS production: enable Multiple Applications, and keep the template as it is for now. Sign out and in to the admin UI and decode the token: its `aud` holds the first entry of `authKitAudiences` (if staging found that the template's `aud` wins, it holds only `https://2s.42for.net` until step 4). If it holds neither, roll back now. If the first entry doesn't match what staging found, fix it; the second entry still lets everyone in.
4. If staging decided so, drop `aud` from the production JWT template.
5. Check: sign out and in to the admin UI, and `sform account` from a fresh sign-in; both work, also after 5 minutes (a refresh). The decoded `aud` holds the first entry of `authKitAudiences`.
6. `parameters/prod.bicepparam`: remove `'https://2s.42for.net'` from `authKitAudiences`. Pull request, what-if (`- Auth__AuthKit__Audiences__1`, nothing else), create. Check step 5 again. Until this step the API logs a warning at every start, `Auth:AuthKit:Audiences lists the single Auth:AuthKit:Audience …`; afterwards Application Insights (`traces`) shows it no more.
7. Only now create the other product's application (with its own API key, [decisions](decisions.md#one-workos-environment-for-the-products-of-42fornet), point 2). Check that a request to `https://api.2s.42for.net/api/v1/access/account` with a fresh token of it (sign in right before, `exp` minutes away) gets `401`, while the same request with a 2S token gets `200`.
8. The exhibition playground, only if it is deployed ([runbook](runbook-exhibition.md#later-changes-of-the-sign-in)), follows every change of the list: steps 2 and 6, and a rollback, set the same `authKitAudiences` in `parameters/prod.exhibition.bicepparam`, in the same pull request, and run `exhibition.bicep` right after `main.bicep`; what-if (expect only `Director__Visitors__Audiences__<n>` on `prod-2sx-director-ca`), then create. The Director validates a visitor's token by the same audiences as the API: with a list that lacks the audience of the tokens, a start of a scenario answers `401`. The SPA needs no change.

**Rollback.** Put the values that the 2S tokens carry now (decode a fresh one) into `authKitAudiences`, and run the what-if and create again. Once another application exists, list only values that are the 2S applications' own (checked as in staging step 8: the other application's tokens don't carry them), never `https://2s.42for.net` or another value every application gets; if the 2S tokens carry no such value, stop and keep the list as it is: a `401` for 2S is the safe failure, accepting every product's tokens is not. While no other application exists, the steps below apply. Removing the parameter instead makes the API check `Auth__AuthKit__Audience` alone, so do that only while no other application exists and the 2S tokens still carry `https://2s.42for.net`: if step 4 dropped the template's `aud`, give the production template `"aud": "https://2s.42for.net"` again first, and check a fresh token. Keep that single setting: a build of the API from before 424-239 reads only it, and without it would check no audience. Such a build refuses every 2S token once WorkOS no longer puts `https://2s.42for.net` into them, and accepts the other product's tokens if WorkOS still does.

## Adding the API's Sentry project

Tracked in [424-248](https://linear.app/424fun/issue/424-248/report-the-apis-errors-to-sentry). The API reports its errors to Sentry only with the app setting `Sentry__Dsn`; until then it sends nothing ([error reporting](../Storyteller/error-reporting.md)).

1. Sentry (EU, `de.sentry.io`): **Projects → Create project**, platform .NET, name `2s-api`; copy its DSN (`https://<key>@o<org>.ingest.de.sentry.io/<project>`). Spike protection of the organization is on (phase 9). Give the client key a rate limit (**Project settings → Client Keys → Configure → Rate limit**, e.g. 100 events an hour): the API's own throttle is per instance and restarts with it.
2. `parameters/prod.bicepparam`: `sentryDsn = '<dsn>'`; commit through a pull request; what-if (expect only a `Modify` of `prod-2s-api-fa/appsettings`: `+ Sentry__Dsn`, nothing removed), then create. Changing the app settings restarts the Function App.
3. If the running build of the API predates the Sentry SDK (424-248), publish the API from an up-to-date `main` as in phase 11.1. The order of 2 and 3 doesn't matter: an older build ignores the setting, a newer one without it sends nothing.
4. Check as in [error reporting](../Storyteller/error-reporting.md#check-it-in-production): one event in `2s-api` with the transaction `queue ProcessViewTransfer`, the environment `production` and the release `42.Platform.Storyteller.Api.Functions@<version>`.

## Turning the exhibition on

Tracked in [424-267](https://linear.app/424fun/issue/424-267/admin-ui-onboarding-wizard-eu-hosting-security-and-federated-auth-join). The exhibition is the demo project that the onboarding of the admin UI offers to a new user, who joins it as a Reader ([access](../Storyteller/access.md#exhibition)). The API has one only with the three app settings `Exhibition__Organization`, `Exhibition__Project` and `Exhibition__Owner`. Without any of them it answers `404`, and the onboarding has no exhibition step. With one of them only, with two other than the organization and the owner, or with an owner that has white space around it, the API does not start at all: its start validation stops it, and every route fails, so a missing exhibition step and a stopped API are two different cases. With only the organization and the owner (the pins of the [own configuration](#the-apis-own-configuration)), the API starts while `OwnConfiguration__Enabled` is on and offers no exhibition until its own configuration names the project; while it is off, the API does not start. In production it is the data set `exhibit` of DbCreator ([data sets](../Storyteller/data-sets.md)) in the organization `fourth-wall` and the project `toons-and-tyrants` (the names of the set's `set.json`), owned by your account ([decisions](decisions.md#the-exhibition)).

**Keep the order: the seed first, the settings last.**

- Anyone who signs in may register a free organization name and becomes its Owner. The seed takes the names for your account, and it refuses an organization that somebody else owns. So the seed is the first step: until it has run, the names are free for anyone.
- `Exhibition__Owner` is the `--owner` of the seed. The API offers and joins the exhibition only while that account is the Owner of the project **and** no other account is its Administrator or Owner, so the settings never make newcomers members of a project that somebody else manages. The owner's role alone would prove nothing: an Owner can make any existing account an Owner without its consent. So seed first and set the settings after it. Set before the seed, the settings usually give nothing (every request answers `404` and logs a warning), but not always: whoever registers the names first, makes the configured account an Owner and then gives up their own Administrator or Owner role passes the check, with their own content in the project.
- That check tells who manages the project now, not who created it. What somebody wrote into a project before they left it stays, so only the seed as the first step makes the content yours.
- Keep your account the only Administrator or Owner of `fourth-wall.toons-and-tyrants`. A second one switches the exhibition off (`404` and a warning) until that role is removed or lowered. A Contributor does not.
- A visitor sees the project from the moment the settings are live, so the key/value pairs and the check come before them.

1. **Seed** the set as `fourth-wall` / `toons-and-tyrants`, with your WorkOS production user id (`user_01…`, phase 5) as the owner. From the repository root, on an up-to-date `main`:

   ```powershell
   & {
     $ErrorActionPreference = 'Stop'
     $PSNativeCommandUseErrorActionPreference = $true
     try {
       $env:CosmosDb__Connection = az keyvault secret show --vault-name prod-2s-42fornet-kv --name cosmos-connection --query value -o tsv
       $env:CosmosDb__ShouldAcceptAnyCertificate = 'false'    # app.config.json accepts any certificate (the local emulator's)
       dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release -- `
         seed exhibit --organization fourth-wall --project toons-and-tyrants --owner '<user_01…>'
     }
     finally {
       Remove-Item Env:CosmosDb__Connection, Env:CosmosDb__ShouldAcceptAnyCertificate -ErrorAction SilentlyContinue
     }
   }
   ```

   First run it with `--dry-run` added: it writes nothing of the organization, the project and the set, and prints `Would create the organization 'fourth-wall' and the project 'fourth-wall.toons-and-tyrants'.`

   **Expect:** `Created the organization 'fourth-wall' and the project 'fourth-wall.toons-and-tyrants'.` and `1 set seeded`. **Stop** when the seed ends with exit code `2` because the organization `fourth-wall` exists and the owner is not its Owner: somebody else registered the name, and nothing was written. **Stop** also when the dry run would create `the account #…` too: the id is not the id of your account. **Stop** also when this first dry run prints `The project 'fourth-wall.toons-and-tyrants' exists and is used as it is.`: you have not seeded it yet, so somebody created the project before you and made your account its member, and what they wrote would stay.

2. **The key/value pairs.** The seed does not bring them until [424-265](https://linear.app/424fun/issue/424-265) is done. Import the 20 pairs of the set with `sform`, from the repository root, signed in to the production API (`https://api.2s.42for.net/api`) with the same account:

   ```powershell
   sform story kv import src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/key-values.json -p fourth-wall.toons-and-tyrants -v default
   ```

   It shows the plan and asks for a confirmation. One pair is a `Standard` secret with a demo value: its import needs the right to write secrets, and it creates the project's key (`kek-…`) in the vault. The versions of the pairs carry your name, and every visitor reads them.

3. **Check** one resolved read:

   ```powershell
   sform story config exe.acme.hr.rocket-skates --resolved -p fourth-wall.toons-and-tyrants -v default
   ```

   **Expect** the resolved configuration. A binding that cannot be evaluated (`422`, exit code `2`) means a pair is missing: repeat step 2.

4. **The parameters.** In `parameters/prod.bicepparam` set `exhibitionOrganization = 'fourth-wall'`, `exhibitionProject = 'toons-and-tyrants'` and `exhibitionOwner = '<user_01…>'`, the owner of step 1; commit through a pull request; what-if (expect only a `Modify` of `prod-2s-api-fa/appsettings`: `+ Exhibition__Organization`, `+ Exhibition__Project`, `+ Exhibition__Owner`, nothing removed), then create. Set all three: the template leaves the settings out while one of them is empty. Write the owner without white space around it: the API does not start with an owner that has it, or with a name that is not a valid name. Changing the app settings restarts the Function App.
5. If the running build of the API predates the exhibition (424-267), publish the API from an up-to-date `main` as in phase 11.1. An older build ignores the settings.
6. Check: a person who signs up and has no account yet sees the step **Exhibition** in the onboarding of `https://app.2s.42for.net`, and after joining opens `fourth-wall` / `toons-and-tyrants` as a Reader. In Application Insights (`prod-2s-api-appi`, **Logs → traces**) no warning names the `Exhibition` settings. Such a warning has one of four causes, and says which: the project does not exist, the project or its organization is deleted, the account of `Exhibition__Owner` is not its Owner, or another account is an Administrator or Owner of the project ([access](../Storyteller/access.md#when-the-exhibition-is-not-offered)).

To turn the exhibition off, remove the three parameters and run `main.bicep` again. The onboarding then has no exhibition step; the project and its members stay.

## The API's own configuration

Tracked in [424-449](https://linear.app/424fun/issue/424-449) (spec: [The API Reads Its Own Configuration in Production](../Storyteller/specs/2026-12-21%20The%20API%20Reads%20Its%20Own%20Configuration%20in%20Production.md)). The API reads `exe.42.storyteller.system` of `42dotnet.main` from itself, through the .NET provider, as a **Federated machine on its managed identity** `prod-2s-api-mi`: no API key, no secret in the vault ([own configuration](../Storyteller/own-configuration.md#in-a-deployment)). Today it takes three sections: `Clients`, the telemetry settings that `sform` and the admin UI ask for and [what the admin UI shows](#what-the-admin-ui-leaves-out), `Exhibition`, of which the app settings pin the organization and the owner, so the platform can choose only the project, and `Availability`, which [turns a secret level or a machine kind off](#turning-a-machine-kind-or-a-secret-level-off) (a build from 424-458 on).

**Keep the order.** The build first, with the own configuration off; then the identity, the issuer and the machine; then the settings; the admin UI last.

0. **Prerequisites.**
   - A build of 424-449 or later runs: `curl.exe -s https://api.2s.42for.net/api/v1/health/build`. An older build refuses the settings of step 3 and stops.
   - The configuration and its annotation schema of `exe.42.storyteller.system` are stored in `42dotnet.main`, view `default` (`sform story config exe.42.storyteller.system -p 42dotnet.main -v default`): `Clients.Sform` and `Clients.AdminUi` with `SentryDsn`, `PostHogProjectToken` and `PostHogHost`, and `Exhibition` with the project.
   - The members of `42dotnet.main` are the operators only, and the project has no writing machine: every writer of the configuration's chain chooses the clients' telemetry, the exhibition's project and which secret levels are off ([trust](../Storyteller/own-configuration.md#trust)).
   - Nobody deletes `42dotnet` or `42dotnet.main` from now on, nor `42dotnet.deploy-check`, from which every deployment reads its smoke secret: nothing refuses it. Without the first two, new instances start without their configuration; without the smoke secret, every deployment fails its check and is rolled back. Restore a deleted project at once (`sform account points restore 42dotnet.main`): that works until its purge starts, at the earliest `Deletion__RetentionDays` (14 days unless `deletionRetentionDays` sets another value) after the delete, or within minutes after "Delete now" (`sform account points deleted` shows it).
   - An `sform` built from this repository (`dotnet run --project src/Platform/Cli/src -- …`, or a local pack): the published 1.0.3 refuses `--max-lifetime 86700` ("60 to 86400").
1. **The identity's assignment.** "2S Platform Machine Federation" (`8e6538ee-d6cf-49f6-9663-efbcebd0b12f`, `ownConfigurationAppId` of `prod.bicepparam`) requires an assignment since the exhibition playground's identities got theirs, so `prod-2s-api-mi` gets no token for it until it has one. As an Application Administrator, from the repository root:

   ```powershell
   ./src/Platform/Deployment/scripts/New-MachineFederationApplication.ps1 -IdentityName prod-2s-api-mi -ResourceGroup prod-2s-eusec-rg
   ```

   **Expect** `Application '2S Platform Machine Federation' exists: 8e6538ee-…`, `The identity prod-2s-api-mi (<object id>) is assigned …` and `… requires an assignment.` The playground's assignments stay. A `ClientId` other than `ownConfigurationAppId` means another application: stop.
2. **The policy, the trusted issuer and the machine** in `42dotnet.main`. Creating a machine needs a sign-in of the last 10 minutes; if `sform` ends with `44` and `StepUpRequired`, sign in again and repeat the command.

   ```powershell
   sform account set -p 42dotnet.main -v default
   sform account machine machine-auth -p 42dotnet.main                                   # the kinds now
   sform account machine machine-auth -k api-key -k federated -d api-key -p 42dotnet.main   # keep every kind it listed, and add federated
   sform account machine issuer set entra --issuer https://sts.windows.net/86327991-3898-4353-a87e-506e3e27a36e/ --max-lifetime 86700 `
     --description 'Managed identities of the 42for.net tenant, for 2S Platform Machine Federation' -p 42dotnet.main
   $subject = az identity show -g prod-2s-eusec-rg -n prod-2s-api-mi --query principalId -o tsv   # the object id, never the client id
   sform account machine create -a exe.42.storyteller.system --scope configuration-read `
     --issuer entra --audience api://8e6538ee-d6cf-49f6-9663-efbcebd0b12f --subject $subject -p 42dotnet.main
   ```

   **Note the `Id`** of the machine: `ownConfigurationMachineId`. It has `Configuration.Read` only, restricted to the key, without `Secrets.Read`: the document needs no secret.
3. **The parameters.** In `parameters/prod.bicepparam` set `ownConfigurationMachineId = '<Id>'` and `ownConfigurationEnabled = true`; keep all three exhibition values for now. Commit through a pull request, then what-if, in `src/Platform/Deployment` with the `PLATFORM_OWNER_*` variables set (phase 2):

   ```powershell
   az deployment sub what-if --name prod-2s-main --location swedencentral `
     --template-file main.bicep --parameters parameters/prod.bicepparam `
     --exclude-change-types NoChange Ignore
   ```

   **Expect** only a `Modify` of `prod-2s-api-fa/appsettings`: `+ OwnConfiguration__Enabled`, `+ STORYTELLER_ENDPOINT`, `+ STORYTELLER_KEY`, `+ STORYTELLER_CLIENT_ID`, `+ STORYTELLER_MANAGED_IDENTITY_RESOURCE`, `+ STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` and `+ STORYTELLER_REFRESH_INTERVAL` (`150s`), and nothing removed. If `main.bicep` has not run since the claude.ai connector was trusted (`mcpTrustedClientIds`, 424-449), the same `Modify` also adds `+ Auth__TokenExchange__Actors__0__TrustedClientIds__0` (`https://claude.ai/oauth/mcp-oauth-client-metadata`); anything else is a reason to stop. Then `create`, without the what-if's `--exclude-change-types`:

   ```powershell
   az deployment sub create --name prod-2s-main --location swedencentral `
     --template-file main.bicep --parameters parameters/prod.bicepparam
   ```

   Changing the app settings restarts the Function App.
4. **Check**, within a few minutes of the restart:
   - Application Insights (`prod-2s-api-appi`, **Logs → traces**): "The API reads its own configuration @42dotnet.main.default.exe.42.storyteller.system, the sections Exhibition, Clients, Availability, as Federated." and then "Applied version … of the configuration @42dotnet.main.default.exe.42.storyteller.system". No warning of the provider.
   - The clients' settings, as `sform` and the admin UI ask for them:

     ```powershell
     curl.exe -s https://api.2s.42for.net/api/internal/v1/clients/configuration -H 'X-2S-Client-Key: 2s-client-e424f6210d0ab1435c3a1d64116a8af8'
     ```

     **Expect** `Sform` and `AdminUi` with the values of the document, not `{}`. A `503` `ClientsConfigurationUnavailable` with `Retry-After: 5` comes from an instance that has just started and not read its own configuration yet (a few seconds after a cold start); ask again.
   - The access audit of `42dotnet.main` in the admin UI names the machine's token exchange, about once a day per instance.
   - `GET v1/access/exhibition` still offers `fourth-wall` / `toons-and-tyrants`.

   **When it reads nothing:** a `401` or `403` of the token endpoint in the traces means the rule of the machine (the issuer without its trailing slash, the client id as the subject, `federated` not in the policy) or a missing assignment (step 1), or that `42dotnet.main` or `42dotnet` was deleted (`sform account points deleted`; restore it); the exhibition runbook lists the same causes ([its step 7](runbook-exhibition.md)). Fix the rule with `sform account machine rules <Id> --issuer entra --audience api://8e6538ee-d6cf-49f6-9663-efbcebd0b12f --subject $subject -p 42dotnet.main`; the API reads again at its next poll.
5. **The admin UI's telemetry from the platform.** In the GitHub environment `prod.42.Platform`, set `VITE_TELEMETRY_ORIGINS` to the origins of the document's Sentry DSN and PostHog host, separated by a space (for example `https://o1.ingest.de.sentry.io https://eu.i.posthog.com`), then delete `VITE_SENTRY_DSN`, `VITE_POSTHOG_PROJECT_TOKEN` and `VITE_POSTHOG_HOST`, and run `Platform.UI.Admin.yml` from `main`. **Check:** in the browser's network tab of `https://app.2s.42for.net`, the request to `internal/v1/clients/configuration`, and events reaching Sentry and PostHog without a block of the content security policy in the console. `sform` asks the same endpoint, and the platform's values win over its built-in ones.
6. **Optional, after some days: the project from the platform.** Set `exhibitionProject = ''` and run `main.bicep` (what-if: `- Exhibition__Project` only). The organization and the owner stay as the pins; the exhibition is not offered (`404`) from the restart until the first read names the project, about a minute. **Check** `v1/access/exhibition` again. From then on a change of `Exhibition.Project` in the document applies within a poll.

**Turning it off.** Set `ownConfigurationEnabled = false` and all three exhibition values, and run `main.bicep`. The machine, the issuer and the assignment can stay. Do this before any rollback of the API to a build from before 424-449 ([Rolling back the API](#rolling-back-the-api)), and set the admin UI's telemetry variables of step 5 back first if the API's answer is to stay `{}` for a while.

## A key of its own for the HSM level

Tracked in [424-597](https://linear.app/424fun/issue/424-597) ([the HSM level](../Storyteller/key-values.md#the-hsm-level), [spec](../Storyteller/specs/2026-12-31%20A%20Key%20of%20Its%20Own%20for%20the%20HSM%20Level.md)). Both secret levels keep their keys in the one Premium vault. Before 424-597 they also used the same names, so the HSM level took the software key of the Standard level when that one came first. Since then the HSM keys have names of their own (`hsm-…`), and the API refuses an HSM key that is not in hardware. No project used the level before the change, so production had no secret to move.

**The order matters: the setting first, then the code.** The setting makes a rollback safe, because an older build has the prefix `kek-` as its default.

1. **The setting.** After the merge, before you approve the deployment of the API: `what-if` and `create` of `main.bicep` from an up-to-date `main`, as in [phase 2](#2-first-run-of-mainbicep-c2c9). **Expect** only `+ KeyValues__Protection__Hsm__KeyNamePrefix` in `prod-2s-api-fa/appsettings`. The Function App restarts.
2. **The code.** Approve the deployment (phase 11.1).
3. **Prove it**, in a test project (never a customer's): store a Standard secret, then allow HSM, then store an HSM secret. **Settings → Secrets** shows two keys, `kek-…` and `hsm-…`. Their types:

   ```powershell
   az keyvault key show --vault-name prod-2s-42fornet-kv --name <kek-…> --query "{type:key.kty, platform:attributes.hsmPlatform}" -o table   # RSA
   az keyvault key show --vault-name prod-2s-42fornet-kv --name <hsm-…> --query "{type:key.kty, platform:attributes.hsmPlatform}" -o table   # RSA-HSM  2
   ```

4. **After the next full run of the hourly timer**, no stored version of the level names another key. In the Data Explorer, container `organizations`:

   ```sql
   SELECT c.Organization, c.PartitionKey, COUNT(1) AS Versions FROM c
   WHERE c.Content.Protection = "Hsm" AND NOT CONTAINS(c.Content.Encrypted.KeyId, "/keys/hsm-")
   GROUP BY c.Organization, c.PartitionKey
   ```

   **Expect** nothing. Secrets of a deleted project may show until its purge removes them, or until the next hourly run moves them after a restore. For any other project, choose **Rotate now** for HSM there, wait for the hourly run and query again. Don't rotate the Standard key of that project before the re-wrap is complete: a rotation replaces the open re-wrap of the other level.
5. **Only then the public texts**: the HSM row of the public security page ([424-274](https://linear.app/424fun/issue/424-274)) and the printed security overview, which until now tell the reader not to rely on HSM.

**When it goes wrong**, the log says so (`union traces, exceptions | where severityLevel >= 2`):

| The log | What it means |
| --- | --- |
| `The Hsm key-encryption key … is refused: version … has the type RSA, not RSA-HSM` | Something other than the API made a key, or a version of it, under the name. New HSM secrets of the project answer `501 ProtectionNotConfigured`; the existing ones stay readable. Find out what it is and who could make it: `az keyvault key list-versions --vault-name prod-2s-42fornet-kv --name <hsm-…>` shows when each version was created, and `az role assignment list --scope <the vault's id> --include-inherited -o table` who may create keys. The vault's audit log names the caller, but only while it is on (`keyVaultAuditLogsEnabled` in `prod.trial.bicepparam`, off at present). **Rotate now** doesn't help, because a rotation keeps the type of the newest version. Add a version of the right type: `az keyvault key create --vault-name prod-2s-42fornet-kv --name <hsm-…> --kty RSA-HSM --size 2048 --ops wrapKey unwrapKey` (not tried against Azure yet), then choose **Rotate now** for HSM in the project, which re-wraps its secrets. Never delete the key: older versions of secrets may be locked with it |
| `The key/value maintenance of … failed for the Hsm key` | The check of that project's HSM key failed (the exception says why); its other keys and an open re-wrap went on. A key that still has to be replaced is tried again every hour, any other at the next daily check |
| `The former Hsm key of … is not replaced yet: it waits for the open re-wrap of the … level` (a warning) | Normal for an hour. When it stays, the other level's re-wrap can't finish: look for `Could not re-wrap` in the log, or for a level that the deployment turned off. **Rotate now** for HSM gives up on the other re-wrap and moves the HSM secrets first |
| `The re-wrap of the … secrets of … is not complete: a stored version failed unexpectedly` (an error, once per hourly run) | The vault refused a version or didn't answer, or the code has a defect; the exception says which, and the warnings `Could not re-wrap …` name every version. When the vault refuses to unwrap with the key that locks a version now (a missing right, a disabled or deleted key), reads of that secret fail too, so look at it at once; when only the wrap with the new key fails, the secrets stay readable. Every hourly run tries again, unless somebody rotated the key of the other level meanwhile, which replaces the re-wrap |
| `The former … key of … is being replaced: a re-wrap moves the stored versions from … to …` (a warning) | The project got a key with the present prefix. After this upgrade it is expected once for each project that used HSM before, and in production there was none. Otherwise somebody changed a `KeyNamePrefix`, which moves every project that uses the level: compare the app settings with `functions.bicep`. Putting the prefix back moves the projects back to their former keys |
| The API doesn't start: `The Standard and the HSM level would share their keys: …` | The two prefixes are the same. Put `KeyValues__Protection__Hsm__KeyNamePrefix` back to `hsm-` with `main.bicep` |

## Turning a machine kind or a secret level off

Tracked in [424-458](https://linear.app/424fun/issue/424-458) (why two switches: [decisions](decisions.md#what-the-deployment-and-a-plan-offer)). Both turn a feature off for every organization. Nothing is deleted: the machines, the values and the keys stay, and all of it works again once the feature is on.

| | In the platform | In the app settings |
| --- | --- | --- |
| Where | the section `Availability` of the API's [own configuration](#the-apis-own-configuration), `exe.42.storyteller.system` in `42dotnet.main` | `disabledCredentialKinds` and `disabledSecretLevels` in `parameters/prod.bicepparam` |
| Takes effect | with the next poll of each instance, every 150 seconds, without a restart | with a run of `main.bicep`, which restarts the Function App |
| Turns off | `Hsm`, `Byok`, `Hyok`, and the machine kinds except `Federated`, the default kind (`ApiKey`) and the kind of the API's own machine | the same levels, and the machine kinds; never `ApiKey` or `Federated` here, which the projects and the API's own machine use |
| Turns on | only what it turned off itself | everything it turned off |
| When it can't be read | an instance that has read it keeps it; a new one waits at most 10 seconds, then the app settings alone decide | always applies |
| Use it | to stop a level now, or for a few hours | for what must stay off |

**Today the platform can switch only the secret levels.** The certificate kinds and `ClientCredentials` are off in the app settings, which the platform can't lift, and it can't touch `ApiKey` and `Federated`. The certificate kinds join it once [424-461](https://linear.app/424fun/issue/424-461/enable-mtls-and-machine-certificates-in-production) turns them on.

**What people see while it is off:**

- **A secret level:** creating, changing and revealing its values, an import or an export with them, and every resolved configuration that uses one answer `409 FeatureNotOffered`. An application that reads such a configuration gets that error instead of a document with a part missing, so ask who uses the level first. Listing the pairs, their metadata, deleting them and every other level work.
- **A machine kind:** its machines can't sign in (`401`). A new machine, a reset, a shared certificate and enabling the kind answer `409 FeatureNotOffered`. Listing and deleting its machines work, and a project that has the kind enabled keeps it.

### In the running deployment

You need a build of 424-458 or later (`v1/health/build`), the own configuration on, and the Contributor role or a higher one on `42dotnet.main`. The paths of `-x` need an `sform` built from this repository: the published 1.0.3 would store the whole path as one name.

1. **Turn it off**, here HYOK:

   ```powershell
   sform story config exe.42.storyteller.system -p 42dotnet.main -v default      # what it holds now
   sform story config set exe.42.storyteller.system -x "Availability.SecretLevels.Hyok=false" -p 42dotnet.main -v default
   ```

   A machine kind goes the same way: `-x "Availability.MachineKinds.ClientCredentials=false"`. The command merges, so `Clients` and `Exhibition` stay as they are.

   **When it ends with `2` and names a violation of the schema**, the annotation schema of the key doesn't know the section yet. Add it there, then repeat the command: `sform story schema annotation edit exe.42.storyteller.system -p 42dotnet.main -v default`. Don't use `--force`.
2. **Check**, after three minutes. Any member of an organization can ask what it can use. Sign in to `https://app.2s.42for.net` and copy the access token from a request to `api.2s.42for.net` (the browser's developer tools, **Network**, the `Authorization` header without `Bearer `). It lives 5 minutes. Never paste it into a website.

   ```powershell
   $headers = @{ Authorization = "Bearer $(Read-Host -Prompt 'access token' -MaskInput)" }
   $features = Invoke-RestMethod 'https://api.2s.42for.net/api/v1/access/points/42dotnet/features' -Headers $headers
   $features.MachineCredentialKinds + $features.SecretProtections | Select-Object Name, State
   Remove-Variable headers
   ```

   **Expect** `NotOffered` for what you turned off, and for the three kinds of the app settings. `sform account points get -p 42dotnet` prints the same under **Not available** (as an Administrator). Each instance reads for itself, so ask a few times: an instance that has not polled yet still says `Available`.

   In Application Insights (`prod-2s-api-appi`, **Logs → traces**) each instance logs the change once: "The deployment has these features turned off now: …". A warning that begins with "The section Availability of the API's own configuration:" names what it ignored: an unknown name, a feature the platform can't turn off, or a value that is neither `true` nor `false`, which counts as `false`.
3. **Turn it on again:** the same command with `=true`, and the same check. A name that is missing or `true` follows the app settings. `sform story config versions exe.42.storyteller.system -p 42dotnet.main -v default` shows who changed it and when.

### For good

1. In `parameters/prod.bicepparam` set the whole list, for example `param disabledSecretLevels = ['Hyok']`. A list replaces the default of `main.bicep`, so keep the entries that `disabledCredentialKinds` has.
2. Commit through a pull request, then what-if and create (phase 2). **Expect** only a `Modify` of `prod-2s-api-fa/appsettings`: `+ KeyValues__DisabledProtections__0`, or `+ MachineAuth__DisabledCredentialKinds__<n>`.
3. Check as above, after the restart.

To turn it on again, take the entry out and run it again (`-` in the what-if). Two entries of `disabledCredentialKinds` have a condition: with a certificate kind on, the API starts only with the certificate authority in Key Vault and mTLS ([the machine certificate authority](../Storyteller/authentication.md#the-machine-certificate-authority)).

### What the admin UI leaves out

Tracked in [424-607](https://linear.app/424fun/issue/424-607). What is turned off stays in the settings of every project as a disabled option with "This deployment doesn't offer it.", which no Administrator can change. Three of the five machine kinds are off in production, so the hosted platform sets `Clients.AdminUi.ShowNotOffered` to `false`: the admin UI leaves out what it doesn't offer, with the settings that belong only to it ([what the admin UI shows](../Storyteller/own-configuration.md#what-the-admin-ui-shows)). It is one value in the platform. `main.bicep` has no parameter for it and needs none.

You need a build of 424-607 or later of the API and of the admin UI, the own configuration on, the Contributor role or a higher one on `42dotnet.main`, and an `sform` built from this repository.

1. **Set it**, once, after the deployment of both:

   ```powershell
   sform story config set exe.42.storyteller.system -x "Clients.AdminUi.ShowNotOffered=false" -p 42dotnet.main -v default
   ```

   The command merges, so the telemetry settings stay as they are. When it ends with `2` and names a violation of the schema, add the boolean to the annotation schema first, as in [step 1 above](#in-the-running-deployment).
2. **Check**, after three minutes:

   ```powershell
   curl.exe -s https://api.2s.42for.net/api/internal/v1/clients/configuration -H 'X-2S-Client-Key: 2s-client-e424f6210d0ab1435c3a1d64116a8af8'
   ```

   **Expect** `"ShowNotOffered":false` in `AdminUi`. Then open the settings of a project that has never used the kinds that are off, in a new tab of `https://app.2s.42for.net` (an open one keeps the former answer for up to 5 minutes): **Machine authentication** shows only `ApiKey` and `Federated`, there is no **Certificate authority** card, and **Only these machines get secrets** has no box **Machines with a certificate**.

**Leave it** when a kind or a level is turned on or off later: what the deployment offers again shows up by itself. What a project uses stays visible with its warning, and so does what the plan of an organization doesn't include. To show everything again, for example to find out why an option is missing, set it to `true`.

## Turning the plans on

Tracked in [424-458](https://linear.app/424fun/issue/424-458) ([plans](../Storyteller/plans.md)). The plan of an organization decides which features it can use: federated machines, certificates, HSM, BYOK and HYOK. API keys, public values and standard secrets are in every plan. The plans are off in production, so every organization has every feature that the deployment offers.

**Keep the order: the build, the definitions, the plans of the organizations, the switch last.** An organization without a plan has the free plan of its type from the day on. Without the definitions, the API takes the plans as unreadable: new things follow the free plan, and an error is in the log.

Who writes `42dotnet.main` decides every plan, so keep its members to the operators.

0. **Prerequisites.**
   - A build of 424-458 or later runs: `curl.exe -s https://api.2s.42for.net/api/v1/health/build`. An older build ignores the settings.
   - **The day.** Choose the day from which the plans decide and tell the Owners before it. Their machines of a kind that the plan doesn't include work for 60 days after that day, their secrets without an end.
   - **Who loses something.** In the portal, **prod-2s-42fornet-cdb → Data Explorer**, container `core`:

     ```sql
     SELECT c.Key, c.Type, c.MachineAuthentication.EnabledCredentialKinds, c.KeyValues.AllowedProtections
     FROM c WHERE c.PartitionKey = 'access' AND STARTSWITH(c.id, 'apt.')
     ```

     It lists every organization and project, with the machine kinds and the secret levels that a project chose (a project without them has the defaults, which every plan includes). An organization without a `Type` is from before the types and counts as commercial. If it belongs to a private person, make it personal first ([the type of an organization](#the-type-of-an-organization)): the free personal plan has federated machines, the free commercial one doesn't.
1. **The definitions.** The data set `plans` holds the five plans and writes them as the configuration of `rst.storyteller` in `42dotnet.main`, view `default`. From the repository root, on an up-to-date `main`, with the owner of `42dotnet` (your `user_01…`, phase 5):

   ```powershell
   & {
     $ErrorActionPreference = 'Stop'
     $PSNativeCommandUseErrorActionPreference = $true
     try {
       $env:CosmosDb__Connection = az keyvault secret show --vault-name prod-2s-42fornet-kv --name cosmos-connection --query value -o tsv
       $env:CosmosDb__ShouldAcceptAnyCertificate = 'false'    # app.config.json accepts any certificate (the local emulator's)
       dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release -- seed plans --owner '<user_01…>'
     }
     finally {
       Remove-Item Env:CosmosDb__Connection, Env:CosmosDb__ShouldAcceptAnyCertificate -ErrorAction SilentlyContinue
     }
   }
   ```

   First run it with `--dry-run` added. **Expect** `The project '42dotnet.main' exists: its access is used as it is.` and one configuration to create.

   **When it says that `rst.storyteller` is skipped** because the document exists, somebody wrote a configuration there before, and a seed never overwrites one. Merge the definitions into it:

   ```powershell
   sform story config set rst.storyteller -i src/Platform/Storyteller/DbCreator/src/data-sets/plans/configurations/rst.storyteller.conf.json -p 42dotnet.main -v default
   ```
2. **Check the definitions:** `sform story config rst.storyteller -p 42dotnet.main -v default` shows `Plans` with `PersonalFree`, `PersonalPlus`, `CommercialFree`, `CommercialStarter` and `CommercialBusiness`, and `IsFree` in one plan of each type. From here on they belong to the platform: change them with `sform`, not with the seed.
3. **The plans of the organizations.** Before the switch, every organization that needs more than its free plan gets one. These are yours:

   | Organization | Uses | Plan |
   | --- | --- | --- |
   | `ui-tests` (the admin UI tests and the journeys) | federated machines, HYOK, BYOK, HSM | `CommercialBusiness` with the add-on `Hsm` |
   | `cli-tests` (the `sform` tests) | the same | the same |
   | `loadtest` (the load test) | API keys and standard secrets | `CommercialFree`: every plan has them |
   | `fourth-wall` (the exhibition and its playground) | the playground's federated machines, public and standard pairs | `CommercialStarter` |

   Add the organizations of `Target:RoleProjects` when a suite acts in another one, and your customers. The plan must be of the organization's type: one of the other type doesn't count. `42dotnet` needs none, because it always has every feature, so the API's own machine and the deployment's smoke check go on.

   ```powershell
   $subscriptions = [ordered]@{
     'ui-tests'    = @{ Plan = 'CommercialBusiness'; AddOns = @{ Hsm = @{} } }      # an add-on without an end is empty
     'cli-tests'   = @{ Plan = 'CommercialBusiness'; AddOns = @{ Hsm = @{} } }
     'loadtest'    = @{ Plan = 'CommercialFree' }
     'fourth-wall' = @{ Plan = 'CommercialStarter' }
   }

   foreach ($organization in $subscriptions.Keys) {
     $file = New-TemporaryFile
     @{ Subscription = $subscriptions[$organization] } | ConvertTo-Json -Depth 5 | Set-Content $file
     sform story set "usg.$organization.storyteller" -p 42dotnet.main -v default
     sform story config set "usg.$organization.storyteller" -i $file -p 42dotnet.main -v default
     Remove-Item $file
   }
   ```

   `ExpiresAt` (UTC, next to `Plan` or in an add-on) ends a plan or an add-on, for example a trial. Create the organization before you give it a plan: a document that is older than the organization belongs to an earlier one of that name and doesn't count.

   **Check** each one: `sform story config usg.ui-tests.storyteller -p 42dotnet.main -v default`. Compare the name of the plan with the names of step 2. Nothing reads these documents before the day, so a wrong name shows only then.
4. **The parameters.** In `parameters/prod.bicepparam` set `plansEnabled = true` and add `param plansIntroducedAt = '2027-02-01T00:00:00Z'` with your day, in exactly this form. Commit through a pull request, then what-if, in `src/Platform/Deployment` with the `PLATFORM_OWNER_*` variables set (phase 2):

   ```powershell
   az deployment sub what-if --name prod-2s-main --location swedencentral `
     --template-file main.bicep --parameters parameters/prod.bicepparam `
     --exclude-change-types NoChange Ignore
   ```

   **Expect** only a `Modify` of `prod-2s-api-fa/appsettings`: `+ Plans__Enabled` (`true`), `+ Plans__IntroducedAt` (the day as you wrote it) and `+ Plans__GraceDays` (`60`), nothing removed. **Stop** when the date looks different: the API doesn't start with a date without a time zone. Then `create`, without the what-if's `--exclude-change-types`. It restarts the Function App.
5. **Check after the restart**, before the day: `v1/health/build` answers, and the smoke check passes (phase 11.1). Every organization still has every feature.
6. **Check on the day.**
   - The features of an organization you have a role on, as in [the check above](#in-the-running-deployment) with its name in the address: `$features.Plan` says `Current` with the name of its plan, and a feature that isn't in it says `NotInPlan`, with `WorksUntil` for a machine kind. `42dotnet` says `None`, because no plan decides there. As an Administrator of it, `sform account points get -p <organization>` prints the same.
   - Application Insights, **Logs**: this query finds nothing. An error with an exception is in `exceptions`, everything else in `traces`.

     ```kusto
     union traces, exceptions
     | where message startswith "Plans:" or tostring(customDimensions.FormattedMessage) startswith "Plans:"
     ```

     An error there names the document that can't be read or a plan without a definition. A warning names a part that was ignored.
   - The admin UI tests and the `sform` tests pass against production (`Platform.UI.Admin.AutomationTests.yml`, `Platform.Cli.AutomationTests.yml`).

Write one date in the calendar: the 60th day after it. From then on the machines of a kind that isn't in the plan get `403 FeatureNotInPlan`. Give an organization that still needs them its plan before that day.

**When something is wrong:**

- **An organization lost a feature that it should have** (`409 FeatureNotInPlan`, or `403` for a machine): give it the plan or the add-on as in step 3. Something new works at the next try, everything else within a minute.
- **An error "Plans: …" in the log:** fix the document it names, or take the version before (`sform story config versions` and `sform story config restore` with the key, `-p 42dotnet.main -v default`). Until then the last known plan of an organization decides, with the ends it had. Machines with a feature of that plan go on; when the feature reaches its end meanwhile, they work for 60 more days (`plansGraceDays`). For machines whose feature isn't in that plan, the 60 days that started before go on too, so repair the document before they are over. An organization without a last known plan, such as one that nobody used since the plans were turned on, gets something new only when its free plan includes it, and all its machines go on. Existing secrets always go on.
- **A plan is right in the document and still doesn't count:** it is of the other type, it has expired, or it was saved before the organization was created. For the last one, delete the configuration and set it again as in step 3, because saving the same content writes nothing: `sform story config delete usg.<organization>.storyteller -p 42dotnet.main -v default`.
- **Everything is wrong:** set `plansEnabled = false` and run `main.bicep`. Every organization has every feature again after the restart. The documents stay, and `plansIntroducedAt` can stay in the file: it is ignored. In an emergency set the app setting `Plans__Enabled` to `false` by hand first, and commit the same before the next run.

Never move `plansIntroducedAt` while the plans are on and the day has passed: a later one gives everybody every feature until then and starts the 60 days again, an earlier one shortens them. After a pause, set a new day, so that the machines get their 60 days.

## The type of an organization

An organization is personal or commercial. A person has at most one personal organization, and its Owner can turn it into a commercial one in the admin UI, but not back. The way back is the operator's:

```powershell
& {
  $ErrorActionPreference = 'Stop'
  $PSNativeCommandUseErrorActionPreference = $true
  try {
    $env:CosmosDb__Connection = az keyvault secret show --vault-name prod-2s-42fornet-kv --name cosmos-connection --query value -o tsv
    $env:CosmosDb__ShouldAcceptAnyCertificate = 'false'    # app.config.json accepts any certificate (the local emulator's)
    dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release -- organization type <organization> Personal --account '<user_01…>'
  }
  finally {
    Remove-Item Env:CosmosDb__Connection, Env:CosmosDb__ShouldAcceptAnyCertificate -ErrorAction SilentlyContinue
  }
}
```

- `--account` is the Owner whose personal organization it is. Leave it out when the organization has one Owner, or with `Commercial`.
- **Expect** `The organization '<organization>' is Personal now, it was Commercial (of the account user_01…).` It writes the organization and its account, creates and seeds nothing, and the access audit gets the record `OrganizationTypeChanged`, "By the operator of the platform."
- For an organization that is personal already it says so. When its account didn't name it, which a [rollback](#rolling-back-the-api) can cause, the command repairs that and adds `The account didn't name it, and does now.`
- It ends with `2` and changes nothing when the organization or the type is unknown, the account isn't its Owner, or the account has another personal organization. It doesn't check whether the person signed up as a business: ask first.
- With the plans on, a plan of the earlier type doesn't count any more: give the organization one of its new type ([step 3](#turning-the-plans-on)).

Use it when an Owner switched by mistake, for an organization of a private person from before the types (they count as commercial), and after a [rollback](#rolling-back-the-api) that lost the type.

## Publishing a new version of an agreement

Tracked in [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and). The API asks for the [agreements](../Storyteller/access.md#agreements) with the four app settings `Legal__CustomerLicenseVersion`, `Legal__CustomerLicenseUrl`, `Legal__DataProcessingVersion` and `Legal__DataProcessingUrl`. A new account accepts the current versions with its creation, and an account whose record lacks them is asked once by the admin UI, at its next sign-in. A person who signs up as a private person accepts the Customer License Agreement only, and the clients link the privacy policy of the optional `Legal__PrivacyPolicyUrl` instead ([424-357](https://linear.app/424fun/issue/424-357/ask-in-the-onboarding-wizard-whether-a-person-signs-up-as-a-business)). `prod.bicepparam` sets version `0.1` of both documents and the privacy policy `https://42for.software/legal/privacy-policy` (`legalPrivacyPolicyUrl`). The privacy policy has no version: move it by changing its URL, after the page is published there.

**Keep the order: the document first, the parameters after it.** The clients link the URL of the settings, and a version that is live before its document is published asks people to accept a text they cannot read.

1. **Publish** the new version of the document at its URL on 42for.software, with its version and date, and keep the earlier versions available (CLA 13). For a change that the Owners must hear of before it applies (CLA 13: at least 30 days), decide the date it applies from.
2. **The parameters.** In `parameters/prod.bicepparam` set the new `legalCustomerLicenseVersion` (or `legalDataProcessingVersion`), as the document names it: versions are compared as written, and `0.10` is not newer than `0.9`, only another version. Change the URL only if the document moved. Set `legalCustomerLicenseEffectiveFrom` (or `legalDataProcessingEffectiveFrom`) to the date it applies from, `yyyy-MM-dd`, or leave it empty. Commit through a pull request; what-if (expect only a `Modify` of `prod-2s-api-fa/appsettings`: `~ Legal__CustomerLicenseVersion`, and `+ Legal__CustomerLicenseEffectiveFrom` with a date, nothing removed), then create. Changing the app settings restarts the Function App. Never leave one of the four empty: a part of them, or a date without them, fails the deployment before anything is written, so a mistake in the parameters never turns the agreements off.
3. **What changes** from the restart:
   - A client that creates an account with the earlier versions gets `409 AgreementVersionsOutdated`, whose message names the new versions. The admin UI loads them again and asks again; `sform account register` prints them and asks to run the command again.
   - Every account is asked once at its next sign-in in the admin UI, the Owners too. The question is the notice of the change: the acceptance of an Owner stores a notice for each organization it owns, with the time and the configured dates.
   - Nothing else is refused: `sform`, machines and the MCP server keep working for an account that has not accepted.
4. **Check:** sign in to `https://app.2s.42for.net`. The admin UI asks; after the acceptance, the account page lists it with the new versions, "when you signed in". `GET https://api.2s.42for.net/api/v1/access/agreements` with a fresh token names the new version.

**The first time** (the release of 424-279), the four settings come with the next run of `main.bicep` (`+ Legal__…`, four of them). Deploy the admin UI that sends the versions before the API that checks them, or with it: an older admin UI or an older `sform` creates no account against an API with the settings (`409 AgreementVersionsOutdated`). The admin UI goes out on its merge to `main` (`Platform.UI.Admin.yml`), so publish the API (phase 11.1) after it. An older build of the API ignores the settings.

**The privacy policy** (the release of 424-357) comes with the next run of `main.bicep` (`+ Legal__PrivacyPolicyUrl`). Publish the page at its URL first. The same release asks every sign-up whether the person signs up as a business or as a private person, and their age: an older admin UI or an older `sform` creates no account against it (`400 SignUpIncomplete`), so deploy the clients that ask with the API, as the first time.

**Roll forward, not back.** Once accounts have accepted, an API or a `2sInitDb` older than 424-279 drops the record: it reads an account without `Agreements` and writes it back so whenever a membership of that account changes (a grant, a role change, an accepted invitation, a join of the exhibition, a new project, a seed). Those accounts are asked again later, and the time and the way they first accepted are lost. An API or a `2sInitDb` older than 424-357 drops `SignedUpAs` and `AgeConfirmed` of the entries in the same way: a private person's entry, which has no DPA version, then drops out of the account, and a business entry reads as before. Fix a broken release with a newer build; if a rollback can't be avoided, keep it short, and seed nothing meanwhile.

To stop asking for agreements, remove the four parameters, the two dates and the privacy policy, and run `main.bicep` again: the API checks and records nothing from its restart, and the accounts keep their records.

## Operating the purge

Tracked in [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore). Owners delete organizations and projects, and Administrators views, with `sform` or the admin UI; a deleted target stays restorable until its purge starts, at the earliest `Deletion__RetentionDays` (14 days unless `deletionRetentionDays` sets another value) after the delete, or within minutes after "Delete now"; the API purges it in the background ([deletion](../Storyteller/access.md#deletion)). Nothing needs an operator in the normal case. The purge is the timer function `DeletionTimer` of `prod-2s-api-fa`, every minute: one run at a time for the whole deployment, at most 4 minutes each, at most `Deletion__MaxRequestUnitsPerSecond` (200 RU/s) of Cosmos DB; what its runs take of the free grant is in the [costs](cookbook-azure-production.md#18-costs-to-expect). Its jobs are the items `del.{id}` of the container `core`, partition `access`. The settings change through `deletionRetentionDays` and `deletionMaxRequestUnitsPerSecond` of `parameters/prod.bicepparam` (see [Later](#later)).

**Watching it.** In Application Insights (`prod-2s-api-appi`, **Logs**):

```kusto
// The purge's runs, starts, pauses, failures and ends, newest first; never a value. A message logged with its error is in
// the table exceptions, where the message is the error's own.
union traces, exceptions
| where timestamp > ago(7d)
| extend text = coalesce(tostring(customDimensions.FormattedMessage), message, outerMessage)
| where text startswith "The purge" or text startswith "The deletion" or text startswith "The previous run of the purge"
    or text startswith "The purged organization" or text startswith "The name of the purged" or text startswith "Releasing the names of purged"
    or text startswith "Cosmos DB throttled a batch of the purge"
| project timestamp, severityLevel, text, error = outerMessage
| order by timestamp desc
```

| Message | Meaning |
| --- | --- |
| `The purge run worked on … deletions and spent … RU in … s.` | A run that had work; a run without work logs nothing |
| `The purge … of the … runs from the stage ….` / `… paused at the stage … at the end of its slice.` | A purge starts or goes on; it continues in the next minute's run |
| `The purge … is done: … machines, … credentials, … items, … keys, … archives, … invitations, … accounts, … RU.` | A purge ended; the deletion is `Purged` with this report, and the name is free 6 minutes later |
| `The purge … failed at the stage … (… in a row); it is tried again at ….` (Warning) | A failed attempt, with its error: see below |
| `The purge … of … stopped without saving its state.` (Error) | A run could not write its job, so the job keeps its last checkpoint; it is taken over like a crashed run |
| `The previous run of the purge … did not finish (… in a row) …` (Warning) | A run crashed or the instance went away; the next run took the job over after its 5-minute lease |
| `The purge … waits: the deployment protects its target.` (Warning) | The exhibition's organization or project was deleted: see below |
| `The purged organization … is bound to a dedicated Managed HSM …` (Warning) | Its name stays reserved: see below |
| `Cosmos DB throttled a batch of the purge …` | A `429`; the batch waits and is repeated up to 10 times |

`requests | where name == "DeletionTimer"` shows that the timer runs at all, one invocation a minute. The deletions themselves are in the access audit of the organization (`AccessPointDeleted`, `AccessPointRestored`, `AccessPointPurged`, and the same for views), with the report of each purge.

**The open jobs.** The Owners see their own deletions with `sform account points deleted` and on the admin UI's **Organization settings**. The operator lists every open job in the portal: the Cosmos DB account → **Data Explorer** → `42.Platform.2S` → `core` → **New SQL Query**:

```sql
SELECT c.id, c.Kind, c.Key, c.View, c.Status, c.Stage, c.Attempts, c.LastError, c.NextAttemptAt, c.LeaseUntil, c.PurgeAfter
FROM c
WHERE c.PartitionKey = 'access' AND STARTSWITH(c.id, 'del.') AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status)
  AND c.Status IN ('Pending', 'Purging', 'Failed')
```

Only read there: every change of a job, an access point or a tombstone goes through the API, which writes them together in one transactional batch with their ETags.

**A failed purge** (`Failed`) goes on by itself from its checkpoint: 1, 5, 15 and 60 minutes after a failure, then every 6 hours, until it succeeds. The purge loses no progress meanwhile, but what its finished stages removed is gone for good, so the target cannot be restored any more (`409 DeletionInProgress`); "Delete now" does not hurry it. The Owners read `LastError` too, so it names no resource of the deployment: it is the platform's own message, or the stage and the HTTP status of the service that refused, such as "Deleting the encryption keys failed (HTTP 403).". The error itself is in Application Insights: in the query above, the line of the failure (`error`), or `exceptions | where tostring(customDimensions.FormattedMessage) contains "<DeletionId>"` with its stack. Fix the cause and wait for `NextAttemptAt`:

- "ClientCredentials machine access is not configured for this deployment.": a machine of the kind `ClientCredentials` whose provider (Entra ID, Keycloak or the AuthKit machine organization) the deployment no longer configures. The purge never leaves a registration at the identity provider behind, so it waits until the provider is configured again.
- "Deleting the encryption keys failed (HTTP 403).": the API's identity may not delete keys. On the vault it needs **Key Vault Crypto Officer** (`modules/keyvault.bicep` assigns it; it allows the delete, and purge protection keeps anyone from purging). In a Managed HSM it needs the local role **Managed HSM Crypto User**, which allows the delete (the local **Managed HSM Crypto Officer** recovers and purges deleted keys, and deletes none).
- "Deleting the export and import archives failed (HTTP 403).": the identity's **Storage Blob Data Owner** on the storage account (`modules/storage.bicep` assigns it), which deletes the export and import archives.
- `HTTP 429`, beyond the retries: the account is busy; the purge's own budget is `Deletion__MaxRequestUnitsPerSecond`, so a lower value (50 at least) leaves more of the free tier's 1000 RU/s to the API.

**A job that does not move.** A `Purging` job whose run crashed is taken over once its lease (`LeaseUntil`) has passed, and counts as a failure. A job of a project or a view waits while a job of its organization (and a view's job while its project's) runs or is due; the organization's purge then finishes it as `Purged` with `SupersededBy`. A `Pending` job whose `LastError` is "The exhibition uses this target." belongs to the exhibition's organization or project, deleted before the `Exhibition__*` settings, or the project of the [API's own configuration](#the-apis-own-configuration), named it: the purge leaves it `Pending` (restorable) and looks again a day later. Either restore the target, or take it out of whatever names it (the exhibition parameters, as in [Turning the exhibition on](#turning-the-exhibition-on), with the own configuration on also `Exhibition` in its document) and let the purge run. "The project of the organization's exhibition is not known yet …" belongs to another project of the pinned organization whose purge was due right after a start: the next look, 5 minutes later, goes on by itself.

**The name.** A purged organization or project leaves a stub of its access point for 6 minutes, longer than any cache of an instance that is keyed by its name; meanwhile a new organization or project of that name answers `409 AccessPointExists` ("The name … is not free yet."). A new project of the name gets keys of another name in the vault (its instance), so the deleted key of its predecessor, recoverable for 90 days, never blocks it. Production binds no organization to a dedicated Managed HSM. Once one is bound (`KeyValues__Protection__OrganizationManagedHsms__<organization>`, added to `modules/functions.bicep`), the purge of that organization keeps its name reserved, so a new organization of the name never uses the previous customer's HSM:

1. The warning above, and the `Notes` of the deletion's report, name the organization.
2. Remove the binding from `modules/functions.bicep` through a pull request; what-if (only `- KeyValues__Protection__OrganizationManagedHsms__<organization>` in `prod-2s-api-fa/appsettings`), then create. Changing the app settings restarts the Function App.
3. The next run of the purge logs `The name of the purged … is released: no Managed HSM binding holds it anymore.`, and the name is free 6 minutes later.
4. The pool stays: the purge deleted the organization's keys in it (with **Managed HSM Crypto User**), and its soft delete keeps them recoverable for its retention. Decommission the pool by hand when the customer has left.

**Keys.** The purge deletes the key-encryption keys of a purged project in the vault (`kek-…` and `hsm-…`, the vault's **Keys → Manage deleted keys** lists them); a customer's key (BYOK) is never touched. Purge protection keeps a deleted key for 90 days, and nothing purges it sooner. Recovering one is of no use: the project's secrets are gone with its data. Never purge or delete a key by hand ([key-values](../Storyteller/key-values.md#deleting-the-keys-of-a-purged-project)).

## Later

- Every later infrastructure change: what-if, then create, from an up-to-date checkout, with the two `PLATFORM_OWNER_*` variables. The template owns the app settings: add a setting to `modules/functions.bicep`, never in the portal.
- The step-up window or its escape hatch: `stepUpMaxAgeSeconds` (60 to 86400; the build refuses anything else) and `stepUpEnabled` in `parameters/prod.bicepparam`, through a pull request, what-if (only `Auth__StepUp__*` in `prod-2s-api-fa/appsettings`), then create.
- The restore window of deleted targets or the purge's budget: `deletionRetentionDays` (0 to 365) and `deletionMaxRequestUnitsPerSecond` (50 to 10000) in `parameters/prod.bicepparam`, through a pull request, what-if (only `Deletion__*` in `prod-2s-api-fa/appsettings`), then create. A new window applies to later deletions only ([Operating the purge](#operating-the-purge)).
- Rotating the Cosmos DB key: cookbook, step 7.
- A new version of an agreement: [Publishing a new version of an agreement](#publishing-a-new-version-of-an-agreement).
- A machine kind or a secret level off or on: [Turning a machine kind or a secret level off](#turning-a-machine-kind-or-a-secret-level-off).
- The plans: [Turning the plans on](#turning-the-plans-on). The plan of one more organization: its step 3.
- A workflow for the infrastructure replaces phases 2–8 later (spec, section 10); the API (phase 11.1) deploys from its workflow already.
