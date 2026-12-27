# Runbook: Deploy the Exhibition Playground to Production

The first deployment of the exhibition playground, in order: what you run, what you do by hand in between, every `what-if` with what it must show, and the checks. The playground is the front door of the exhibition (`exhibition.2s.42for.net`) and the applications of Fourth Wall Software that run on it: a Static Web App with the SPA, the Director, which plays the scenarios, and the applications `cad`, `crm`, `hr` and `social`, all in the resource group `prod-2sx-eusec-rg`.

It follows the spec [Exhibition Playground with Demo Applications and Scenarios](../Exhibition/specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md) (sections in brackets, e.g. **[S7.1]**) and continues the [production runbook](runbook-azure-production.md) and the [MCP runbook](runbook-mcp-server.md), which are done. The templates and scripts are in [`src/Platform/Deployment`](../../../src/Platform/Deployment/README.md#the-exhibition-playground). The parts, their settings and their answers are in [The Exhibition Playground](../Exhibition/exhibition.md), and the scenarios in [Scenarios](../Exhibition/scenarios.md).

Everything is PowerShell 7.4+ on Windows, run from `src/Platform/Deployment` of an up-to-date checkout of `main`, unless a step says otherwise. Lines starting with `#` are comments; replace `<…>` with your values.

| Step | What | Mostly | Waits |
| --- | --- | --- | --- |
| 0 | Prerequisites | checks | — |
| 1 | The view `stage` and its seed | admin UI + DbCreator | a minute |
| 2 | The audience of the machines | script | — |
| 3 | The first images | workflow + GitHub packages | a few minutes |
| 4 | The deployment application | script | — |
| 5 | First run of `exhibition.bicep` | template | about 5 minutes |
| 6 | The machine policy, the trusted issuer and five machines | `sform` | — |
| 7 | The machine ids and the second run | template | a few minutes |
| 8 | WorkOS, the API's CORS origin, DNS and the custom domain | dashboard + templates + DNS | propagation, the certificate |
| 9 | The GitHub environment | script | — |
| 10 | `PLATFORM_EXHIBITION_DEPLOY` and the first deployment | workflow | a few minutes |
| 11 | Acceptance, and the first week | checks | a week |
| 12 | The go-live gate and the public pages | a decision + a pull request | — |

Then: [The levers](#the-levers), [The way back](#the-way-back), [The cost](#the-cost) and [Later](#later-changes-of-the-sign-in).

Stop and fix before going on whenever a check fails. Each change of `parameters/prod.exhibition.bicepparam` goes to `main` through a pull request before its run: `exhibition.bicep` owns the settings of the five services, so a run from an old checkout would set them back.

## What is not verified yet

The templates and scripts were built and linted, and the scripts ran against stand-ins for `az` and `gh`. Nothing was deployed, and no command of this runbook ran against Azure, GitHub or WorkOS. So the first run of each step is also its test. Read these with extra care:

- **The what-if lists.** They say what the templates declare. What-if shows a value that exists only after the deployment (a host name, an identity's client id) as an expression, and it may not expand a module that depends on one.
- **The budget of a resource group** (`Microsoft.Consumption/budgets` at group scope) and **the workspace's cap of 0.05 GB a day**: both build; Azure has not accepted them yet.
- **Only the checks of the workflow `Platform.Exhibition.yml` have run on GitHub.** The scripts of its jobs `images` and `deploy` ran only against stand-ins for `az`, `curl` and `dotnet`. Their first runs are their tests:
  - **The first run on a pull request** (pull request 236) passed: the seven .NET test projects on Linux, the SPA's lint, type check, unit tests and build on Node 24, and its Playwright suite in the container `mcr.microsoft.com/playwright:v1.64.0-noble` (14 minutes). The jobs `images` and `deploy` were skipped, as they should be.
  - **The first run by hand on `main`** (step 3) must prove that the skipped job `deploy` leaves no environment `prod.42.Platform.Exhibition` behind, that `dotnet publish -t:PublishContainer` works for the five projects, that the first push of five new packages to `ghcr.io` works with the token of the run, that the look for an image reads the registry's answer for a missing package as "no image yet", and that the job `images` gives all five digests.
  - **The first deployment** (step 10) must prove the sign-in of the new identity, that `az containerapp update` and the reads of a revision work with Container Apps Contributor on the app only, that a new revision of an app with no minimum replica becomes the latest ready one within the 7 minutes that the job waits, the running states that Azure really reports, the answer of `GET /` at each public address, the build of the SPA handed over as an artifact, `node build/write-environment-config.ts` on Node 24, and the upload with `skip_app_build`.
- **The services' answers** in this runbook are those of the code and its tests ([The Exhibition Playground](../Exhibition/exhibition.md)). The services ran against a real platform once, on one machine: a Debug build of the API on the Cosmos DB emulator, with API keys and the Director in its open mode ([what was tried](../Exhibition/exhibition.md#known-limits)). There every application listed its tenants, every scenario of the catalog was played and put back, the schema refused the ten lives of `nine-lives` with `409`, and the view `default` stayed as seeded. They never ran against production, in Azure, on Linux or as containers. A text or a property that differs is a finding: fix the runbook or the service.
- **The machines.** No service ever got a token from a managed identity; only API keys were used. With API keys, on one machine, a reader restricted to `rst.<solution>` listed its AppUsages and read their resolved configurations, and `cad` also the one of its JobInstance (`uxe.acme.cad.anvil-logistics.gravity-suspension-worker`). The federated machines of step 6 are the first of their kind.
- **The lifetime of a managed identity token.** The API refuses a token whose `exp - iat` is larger than the maximum of its trusted issuer, with no skew. No token of a managed identity was ever decoded here. Such a token lives about 24 hours, and Entra dates `iat` five minutes before the issuance: in Microsoft's samples a token that expires in 3,599 seconds has `exp - iat` = 3,900, and the 24-hour managed identity tokens published since 2020 have 86,700. So 86,700 is expected, and step 6 sets that maximum. Since [424-419](https://linear.app/424fun/issue/424-419) the API takes up to 90,000 (25 hours); before, it took at most 86,400, too little for any such token. If the tokens live longer, the check of step 7 fails, and the API's log names their lifetime ([step 7](#7-the-machine-ids-and-the-second-run-s71)).
- **The visitors' tokens.** The Director's validation ran against a test key set, never against a token of AuthKit or the key set of WorkOS; every run so far was started in the open mode. Acceptance check 4 is its first real token.
- **The images.** No image of the five ever ran. The image of `crm` was built once into a local archive; the others were not built.
- **The sign-in of the SPA.** The redirect URI and the sign-out URI of step 8 are what the SPA sends: `<origin>/callback`, and `<origin>/` as the `returnTo` of the sign-out (`app/boot/auth.ts`, `app/stores/session.ts`). No real sign-in, sign-up, callback, sign-out or join of the SPA ran: they are covered only with AuthKit and the API mocked. The SPA never ran against the real services with data, and CORS and the rate limit were never tried from a browser.
- **The cost of a read.** The request units of a resolved read are not measured: the emulator of the local run charges a flat unit. The first week's look at the database is the first measure.
- **Stopping one application** with `az containerapp revision deactivate` ([The levers](#the-levers)) is the MCP runbook's way; it was not tried on an app with at most one replica.

## 0. Prerequisites

- The implementation of [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform) is merged to `main`: `exhibition.bicep` with its modules and scripts, the five services, the SPA, and the workflow `Platform.Exhibition.yml`.
- Production runs the platform, and its API is a build of `main` with [424-419](https://linear.app/424fun/issue/424-419) or a newer one. That build takes a maximum token lifetime of up to 90,000 seconds for a trusted issuer, and step 6 sets 86,700, the lifetime of a managed identity's token. An older build takes at most 86,400, so it would refuse every exchange of step 7 ([what is not verified yet](#what-is-not-verified-yet)). The check is at the end of this step.
- The exhibition is on: `fourth-wall` / `toons-and-tyrants` is seeded in the view `default`, and your production account is its Owner and its only Administrator or Owner ([Turning the exhibition on](runbook-azure-production.md#turning-the-exhibition-on)).
- The MCP server runs. Its always-on replica uses the whole free grant of Container Apps, which is why every warm second of the playground is billed ([The cost](#the-cost)).
- You are the subscription's Owner, an Application Administrator of the tenant, an admin of `akobr/mono.me`, and you can change the WorkOS dashboard (**Production**) and the DNS zone `42for.net`.
- `sform` is signed in to the production API (`https://api.2s.42for.net/api`) with that account.
- Tools: Azure CLI 2.71 or newer with a recent Bicep (`az bicep upgrade`), the GitHub CLI, the .NET SDK of `global.json` (step 1), and Docker for one check of step 3.

```powershell
az account show --query "{name:name, user:user.name, tenant:tenantId}" -o table   # prod-42fornet-sub
cd src/Platform/Deployment
$env:PLATFORM_OWNER_EMAIL = '<your email for the budget alerts>'
az provider show --namespace Microsoft.App --query registrationState -o tsv        # Registered
az provider show --namespace Microsoft.Insights --query registrationState -o tsv   # Registered
az bicep build-params --file parameters/prod.exhibition.bicepparam --stdout > $null; "ok"
```

The exhibition's parameter file reads only `PLATFORM_OWNER_EMAIL`. Step 8 runs `main.bicep` once, which also needs `PLATFORM_OWNER_OBJECT_ID` (production runbook, phase 0).

**Check the AuthKit values.** `authKitDomain`, `authKitCustomDomain`, `authKitClientId`, `authKitAudience` and `authKitAudiences` of `parameters/prod.exhibition.bicepparam` must say what `parameters/prod.bicepparam` says: the Director validates a visitor's token as the API does. `authKitAudience` has no default here, so the file names the value that `main.bicep` derives from the trust domain, `https://2s.42for.net`.

**Check the API's build.** Production must run a build with the bound of 90,000. The check takes the oldest commit of `main` that has that bound: once the bound changes again, `-S` also finds the newer commit that changed it, which production need not have. From `src/Platform/Deployment`:

```powershell
git fetch origin main
$bound = @(git log --reverse --format=%H -S 'MaxTokenLifetimeSeconds = 90000' origin/main -- ../Storyteller/Backend.Core/src/Accessing/Federation/FederationValidation.cs)[0]
$running = (Invoke-RestMethod https://api.2s.42for.net/api/v1/health/build).Commit
git merge-base --is-ancestor $bound $running; $LASTEXITCODE   # 0: production takes up to 90,000
```

`1` means an older build: deploy the API first ([production runbook, 11.1](runbook-azure-production.md#111-the-api)). Any other value means the check could not run: no commit was found, the endpoint did not answer, or the running commit is not in your clone; rely on the check of step 6 then. The issuer command of step 6 checks it once more: an older build refuses it with `400` "The maximum token lifetime must be between 60 and 86400 seconds."

## 1. The view `stage` and its seed [S1, S7.3]

The applications read, and the Director writes, a view of their own: `stage`. The view `default` stays what its seed holds, as the docs promise every visitor.

**Register the view first, by hand.** A seed registers a missing view with the description of the set, `Production`, which is wrong for the stage. In the admin UI, open `https://app.2s.42for.net/fourth-wall/toons-and-tyrants/views`, **New view**, and enter:

| Field | Value |
| --- | --- |
| Name | `stage` |
| Description | `The stage of the exhibition playground. The applications of Fourth Wall Software read it, and the scenarios change it and put it back.` |

**Create view**. Or with `sform`: `sform story views create stage --description '<the description above>' -p fourth-wall.toons-and-tyrants`.

Read the name twice: a view is never renamed. A wrong one can be deleted by an Administrator (`sform story views delete <name> -p fourth-wall.toons-and-tyrants`).

**Then seed the set into it**, with the owner of the exhibition (`exhibitionOwner` of `parameters/prod.bicepparam`, your production account). From the repository root, on an up-to-date `main`:

```powershell
& {
  $ErrorActionPreference = 'Stop'
  $PSNativeCommandUseErrorActionPreference = $true
  try {
    $env:CosmosDb__Connection = az keyvault secret show --vault-name prod-2s-42fornet-kv --name cosmos-connection --query value -o tsv
    $env:CosmosDb__ShouldAcceptAnyCertificate = 'false'    # app.config.json accepts any certificate (the local emulator's)
    dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release -- `
      seed exhibit --organization fourth-wall --project toons-and-tyrants --view stage `
      --owner '<user_01…>' --public-pairs-only
  }
  finally {
    Remove-Item Env:CosmosDb__Connection, Env:CosmosDb__ShouldAcceptAnyCertificate -ErrorAction SilentlyContinue
  }
}
```

First run it with `--dry-run` added: it writes nothing of the set.

- **`--public-pairs-only`** leaves the one `Standard` pair of the set out, so the seed needs no vault. No machine of the playground has a secret scope, and a secret binding stays as stored for them.
- **Expect** `The project 'fourth-wall.toons-and-tyrants' exists: its access is used as it is.`, 30 annotations, 11 schemas, 3 templates and 30 configurations created, the line of `key-values.json` with 19 pairs created and 1 skipped, and the exit code `0`. The project settings are unchanged: the project has them from its first seed.
- **A set with a skipped pair is not recorded.** A later run of the same command reads the set again and finds everything unchanged. It never overwrites a document, so it is safe, also while a scenario plays.
- **Stop** when the dry run would create the organization or the project: a name is wrong. **Stop** on exit code `2`: the owner is not the project's Owner.

**Check:**

```powershell
sform story config exe.acme.crm.rocket-skates --resolved -p fourth-wall.toons-and-tyrants -v stage
```

Expect the resolved configuration, with `crm.tickets.prefix` `BOOM`. The admin UI lists `stage` with your description on **Views**, and shows the same tree in the stage as in `default`.

The seed writes as `System`. From here on, don't change the stage by hand: a change by hand shows your name in its versions to every visitor ([access](../Storyteller/access.md#what-a-visitor-reads)).

## 2. The audience of the machines [S7.3]

The five services sign in to the API as machines federated with their managed identities. Such a machine needs an Entra application that stands for the API as the audience of the identities' tokens ([authentication](../Storyteller/authentication.md#azure-managed-identity)). Production has none yet.

```powershell
$federation = ./scripts/New-MachineFederationApplication.ps1
$federation.ClientId    # storytellerAudienceAppId
$federation.Issuer      # https://sts.windows.net/<tenant id>/ : the trusted issuer of step 6
$federation.Audience    # api://<the same id> : the audience of the machines' rules
```

**Check:**

```powershell
az ad app show --id $federation.ClientId --query "{name:displayName, audience:signInAudience, uris:identifierUris, version:api.requestedAccessTokenVersion, secrets:length(passwordCredentials), certificates:length(keyCredentials)}" -o json
```

Expect `2S Platform Machine Federation`, `AzureADMyOrg`, `["api://<id>"]`, version `null` (v1 tokens), `0` secrets and `0` certificates.

In `parameters/prod.exhibition.bicepparam`:

```bicep
param storytellerAudienceAppId = '<$federation.ClientId>'
```

## 3. The first images [S7.2]

1. Run the workflow **Platform.Exhibition** by hand on `main` (**Actions → Platform.Exhibition → Run workflow**). Its job `images` builds the five images, one job per service, once the three check jobs pass (`services`, `ui`, `ui-e2e`): a red check builds nothing. A commit that has an image already reuses it. The run deploys nothing: the job `deploy` is skipped while the repository variable `PLATFORM_EXHIBITION_DEPLOY` is not set, which is until step 10. The merge of the implementation built no image for the same reason. This is the first run of the workflow on `main`: [what it must prove](#what-is-not-verified-yet).
2. Note the five images of the run: `ghcr.io/akobr/2s-exhibition-director`, `-cad`, `-crm`, `-hr` and `-social`, each with the full commit SHA of the run as its only tag. The summary of each job **Container image (…)** names the image and its digest.
3. Make the five packages public: **github.com/akobr → Packages → 2s-exhibition-… → Package settings → Danger Zone → Change visibility → Public**. It can't be made private again; the images hold no setting and no secret. Check each:

```powershell
foreach ($name in 'director', 'cad', 'crm', 'hr', 'social') {
  "$name $(gh api "/users/akobr/packages/container/2s-exhibition-$name" --jq .visibility)"   # public; needs read:packages
}
```

4. Pull one without signing in, and start it:

```powershell
docker logout ghcr.io
docker pull ghcr.io/akobr/2s-exhibition-crm:<commit>
docker run --rm -p 8080:8080 -e STORYTELLER_ENDPOINT=https://api.2s.42for.net/api `
  -e STORYTELLER_KEY=@fourth-wall.toons-and-tyrants.stage.rst.crm ghcr.io/akobr/2s-exhibition-crm:<commit>
curl.exe -s http://localhost:8080/    # in a second terminal
```

Expect the application's name, Solution and version, `{"app":"crm","solution":"rst.crm","version":"…"}`: `GET /` reads nothing of the platform. Stop the container with Ctrl+C.

In `parameters/prod.exhibition.bicepparam`:

```bicep
param directorInitialImage = 'ghcr.io/akobr/2s-exhibition-director:<commit>'
param cadInitialImage = 'ghcr.io/akobr/2s-exhibition-cad:<commit>'
param crmInitialImage = 'ghcr.io/akobr/2s-exhibition-crm:<commit>'
param hrInitialImage = 'ghcr.io/akobr/2s-exhibition-hr:<commit>'
param socialInitialImage = 'ghcr.io/akobr/2s-exhibition-social:<commit>'
```

## 4. The deployment application [S7.3, S10]

The playground has a deployment identity of its own, `2S Exhibition Deployment`. Its only way in is the GitHub environment `prod.42.Platform.Exhibition`, and its only role is Container Apps Contributor on the five apps. No path leads from the playground to the platform's deployment identity.

```powershell
$deployment = ./scripts/New-DeploymentApplication.ps1 -DisplayName '2S Exhibition Deployment' `
  -GitHubEnvironment 'prod.42.Platform.Exhibition'
$deployment.PrincipalId   # exhibitionDeploymentPrincipalId
$deployment.ClientId      # -DeploymentClientId of step 9
```

The script's last two lines name the platform's parameter file and script. Ignore them: the object id goes into the exhibition's file.

**Check:**

```powershell
az ad app federated-credential list --id $deployment.ClientId --query "[].subject" -o tsv
# repo:akobr/mono.me:environment:prod.42.Platform.Exhibition
az ad app list --filter "displayName eq '2S Platform Deployment'" --query "[0].appId" -o tsv |
  ForEach-Object { az ad app federated-credential list --id $_ --query "[].subject" -o tsv }
# only repo:akobr/mono.me:environment:prod.42.Platform
```

The second answer must not name the new environment: the platform's identity gets no credential for it.

In `parameters/prod.exhibition.bicepparam`:

```bicep
param exhibitionDeploymentPrincipalId = '<$deployment.PrincipalId>'
```

## 5. First run of `exhibition.bicep` [S7.1]

Check `exhibitionBudgetStartDate` in the parameter file: the first day of the current month, or of a later one. Fix it if the month has changed since `2026-12-01`; afterwards never change it. The file keeps `appsExist = false`, `bindCustomDomain = false` and the five machine ids empty.

Commit the values of steps 2 to 4 to `main` through a pull request, pull `main`, then:

```powershell
az deployment sub what-if --name prod-2sx-main --location swedencentral `
  --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect only `Create`**, 21 resources:

- `+ Microsoft.Resources/resourceGroups/prod-2sx-eusec-rg` in `swedencentral`, with the tag `product` `2s-exhibition`
- `+ Microsoft.Consumption/budgets/prod-2sx-budget` in that group: amount 10, `timeGrain` `Monthly`, your start date, the notifications `actual50`, `actual100` and `forecasted100` to your email, no filter
- `+ Microsoft.OperationalInsights/workspaces/prod-2sx-log`: `dailyQuotaGb` 0.05, 30 days
- `+ Microsoft.App/managedEnvironments/prod-2sx-cae`: the workload profile `Consumption`, `appLogsConfiguration.destination` `azure-monitor`, `zoneRedundant` false
- `+ Microsoft.Insights/diagnosticSettings/log-analytics` on `prod-2sx-cae`: `ContainerAppConsoleLogs` and `ContainerAppSystemLogs` to `prod-2sx-log`, `Dedicated`
- `+ Microsoft.Web/staticSites/prod-2sx-app-swa`: Free, `eastus2`
- five times `+ Microsoft.ManagedIdentity/userAssignedIdentities/prod-2sx-<service>-mi`
- five times `+ Microsoft.App/containerApps/prod-2sx-<service>-ca`: the image of step 3, 0.25 vCPU and 0.5 GiB, `minReplicas` 0, `maxReplicas` 1, `cooldownPeriod` 300, the identity, an external ingress on 8080, the three TCP probes, **no** `secrets` and no `customDomains`
- five times `+ Microsoft.Authorization/roleAssignments/<guid>`: Container Apps Contributor (`358470bc-…`) for the deployment identity, each scoped to one app

The environment variables of the first run:

| App | Variables |
| --- | --- |
| `prod-2sx-director-ca` | `STORYTELLER_ENDPOINT`, `Exhibition__Cors__AllowedOrigins__0` and `__1`, `Director__Stage__Organization`, `__Project` and `__View` (`fourth-wall`, `toons-and-tyrants`, `stage`), `Director__Visitors__Issuer` (`https://api.workos.com/user_management/client_01M3…`), `Director__Visitors__Audiences__0` (`https://2s.42for.net`), `Director__Visitors__ClientId` |
| the four applications | `STORYTELLER_ENDPOINT`, `STORYTELLER_KEY` (`@fourth-wall.toons-and-tyrants.stage.rst.<solution>`), `Exhibition__Cors__AllowedOrigins__0` and `__1`, `Exhibition__Director__Url` |

- **No `STORYTELLER_CLIENT_ID`, `STORYTELLER_MANAGED_IDENTITY_RESOURCE` or `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` yet.** The three come together with a service's machine id (step 7). A half-set credential would stop a service at its start.
- **The second CORS origin** is the Static Web App's default host name. The applications and the scenarios answer the SPA there before the custom domain is bound. The sign-in and the join need the custom domain: WorkOS and the API know only that origin.
- **`Exhibition__Director__Url` and the second origin** show as expressions: those host names exist only after the deployment.

A missing value stops the what-if itself with its message, for example `The run that creates the Container Apps (appsExist = false) needs every initial image; missing: hrInitialImage.`

```powershell
az deployment sub create --name prod-2sx-main --location swedencentral `
  --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam
```

If it fails part-way, read the error, fix the cause and run the same command again: every part is idempotent. A failure at the budget or the workspace is one of [the points not verified yet](#what-is-not-verified-yet).

**Check:**

```powershell
$outputs = az deployment sub show --name prod-2sx-main --query properties.outputs -o json | ConvertFrom-Json
$services = $outputs.services.value
$services.PSObject.Properties | ForEach-Object {
  [pscustomobject]@{ Service = $_.Name; App = $_.Value.appName; Host = $_.Value.hostName; Subject = $_.Value.identityPrincipalId }
} | Format-Table -AutoSize

az containerapp list -g prod-2sx-eusec-rg --query "[].{name:name, state:properties.runningStatus, image:properties.template.containers[0].image, min:properties.template.scale.minReplicas, max:properties.template.scale.maxReplicas}" -o table
az containerapp show -g prod-2sx-eusec-rg -n prod-2sx-crm-ca --query "properties.template.containers[0].env[].name" -o tsv | Sort-Object
az rest --url "https://management.azure.com/subscriptions/{subscriptionId}/resourceGroups/prod-2sx-eusec-rg/providers/Microsoft.Consumption/budgets/prod-2sx-budget?api-version=2026-06-01" --query "properties.{amount:amount, start:timePeriod.startDate}" -o json

curl.exe -s "$($services.crm.url)/"                      # {"app":"crm","solution":"rst.crm","version":"…"}
curl.exe -s "$($services.crm.url)/api/tenants"           # 503, "code": "PlatformUnavailable": it has no machine yet
curl.exe -s "$($services.director.url)/api/scenarios"    # the catalog: ten scenarios, each "available": false
curl.exe -s "$($services.director.url)/api/stage"        # "state": "Free", "run": null
```

- **An application without a machine** asks the platform without a credential and gets `401`. So the `detail` of its `503` is "The platform did not let the application read. Its machine is missing or may not read here."
- **The Director without a machine** serves its catalog, with "The Director has no key to the platform, so nothing can be played." as the `unavailable` of every scenario. Its stage is `Free`, and a start would answer `503`.

The first call of an app waits 10 to 30 seconds for a replica. A configuration error stops a container and names the setting: `az containerapp logs show -g prod-2sx-eusec-rg -n prod-2sx-director-ca --type console --tail 50`, and `--type system` for the restarts.

**Restrict the application to the five identities** (recommended): only they then get tokens for `api://<id>` from Entra. The rules of step 6 pin each identity anyway.

```powershell
./scripts/New-MachineFederationApplication.ps1 -IdentityName prod-2sx-director-mi, prod-2sx-cad-mi, prod-2sx-crm-mi, prod-2sx-hr-mi, prod-2sx-social-mi
az ad sp show --id $federation.ClientId --query appRoleAssignmentRequired   # true
```

From then on a new or re-created identity gets no token until the script runs again for it.

## 6. The machine policy, the trusted issuer and five machines [S7.3, S10]

Each service gets its own machine of the exhibition's project: four readers, each restricted to its Solution, and one writer. A machine is no member, so the exhibition stays on.

Creating a machine needs a sign-in of the last 10 minutes. If `sform` ends with `44` and `StepUpRequired`, sign in again ([the clients](../Storyteller/authentication.md#the-clients)) and repeat the command.

**The policy.** The command sets the whole policy, so read it first and keep every kind it lists:

```powershell
$project = 'fourth-wall.toons-and-tyrants'
sform account machine machine-auth -p $project                                  # the kinds now: ApiKey, unless you changed it
sform account machine machine-auth -k api-key -k federated -d api-key -p $project
```

**When it ends with `2` and `FeatureNotInPlan`**, the plans are on ([424-458](https://linear.app/424fun/issue/424-458)) and `fourth-wall` has none with federated machines. Give it `CommercialStarter` first ([Turning the plans on](runbook-azure-production.md#turning-the-plans-on), step 3), then repeat the command.

**The trusted issuer.** The tenant's v1 issuer, with its trailing slash, and the lifetime of a managed identity's token, 86,700 seconds:

```powershell
sform account machine issuer set entra --issuer $federation.Issuer --max-lifetime 86700 `
  --description 'Managed identities of the 42for.net tenant, for 2S Platform Machine Federation' -p $project
```

`$federation` is the answer of step 2; running the script again prints it again.

The API compares `--max-lifetime` with the `exp - iat` of a token, with no skew. The managed identity endpoint caches a token for about 24 hours, and Entra dates `iat` five minutes back, so 86,700 seconds are expected ([what is not verified yet](#what-is-not-verified-yet)). The API takes up to 90,000. An older build of the API refuses this command with `400` "The maximum token lifetime must be between 60 and 86400 seconds.": deploy a newer one first ([step 0](#0-prerequisites)). Step 7 shows whether the tokens live longer, and what to do then.

**The machines.** The subject of each is the object id of the service's identity, never its client id:

```powershell
$outputs = az deployment sub show --name prod-2sx-main --query properties.outputs -o json | ConvertFrom-Json
$services = $outputs.services.value
$audience = $outputs.machineAudience.value      # api://<storytellerAudienceAppId>

# Four readers: Annotation.Read and Configuration.Read, each restricted to its Solution.
foreach ($solution in 'cad', 'crm', 'hr', 'social') {
  $subject = $services.$solution.identityPrincipalId
  "--- $solution"
  sform account machine create -r -a "rst.$solution" --issuer entra --audience $audience --subject $subject -p $project
}

# The writer: Annotation.Write and Configuration.Write with their reads, and no restriction.
$subject = $services.director.identityPrincipalId
sform account machine create -w --issuer entra --audience $audience --subject $subject -p $project
```

- **Note the `Id` of each machine** with its service: the five values of step 7.
- **The readers** see their Solution and what is below it, in every view. They list their AppUsages and read their resolved configurations; key/value pairs reach them only through those.
- **The writer has no restriction**, because a restricted machine cannot write key/value pairs, and one scenario changes a pair. It reaches every view of the project. That it never writes `default` holds by the Director's code and by the template, which refuses that view, not by privilege [S10].
- **No machine has a secret scope.**

**Check:**

```powershell
sform account machine -p $project          # five Federated machines: four with RestrictionTo rst.<solution>, one without
sform account machine issuer -p $project   # entra, https://sts.windows.net/<tenant id>/, 86700 s
```

## 7. The machine ids and the second run [S7.1]

In `parameters/prod.exhibition.bicepparam`:

```bicep
param directorMachineId = '<the writer>'
param cadMachineId = '<the reader of rst.cad>'
param crmMachineId = '<the reader of rst.crm>'
param hrMachineId = '<the reader of rst.hr>'
param socialMachineId = '<the reader of rst.social>'
param appsExist = true
```

`appsExist` makes every later run keep the images that the workflow deployed. Commit through a pull request, pull `main`, then the what-if of step 5.

**Expect** five times `~ Microsoft.App/containerApps/prod-2sx-<service>-ca`: `+ STORYTELLER_CLIENT_ID` (the machine id), `+ STORYTELLER_MANAGED_IDENTITY_RESOURCE` (`api://<storytellerAudienceAppId>`) and `+ STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` (the identity's client id) in the container's `env`; the image unchanged; nothing else. Then the `create` command of step 5. Each app gets a new revision.

**Check**, which is also the first acceptance check: each of the five machines gets its federated token.

```powershell
foreach ($app in 'cad', 'crm', 'hr', 'social') {
  $answer = Invoke-RestMethod "$($services.$app.url)/api/tenants"
  "{0}: {1}" -f $app, (($answer.tenants | ForEach-Object { "$($_.key) $($_.status)$(if ($_.read.error) { ' ' + $_.read.error.code })" }) -join ', ')
}

(Invoke-RestMethod "$($services.director.url)/api/stage").state                                         # Free
(Invoke-RestMethod "$($services.director.url)/api/scenarios").scenarios | Select-Object id, available   # ten, all True
```

| Service | Expect |
| --- | --- |
| `cad` | `exe.acme.cad.anvil-logistics` |
| `crm` | `exe.acme.crm.rocket-skates`, `exe.acme.crm.tunnel-painting`, `exe.globex.crm.talent-acquisition` |
| `hr` | `exe.acme.hr.anvil-logistics`, `exe.acme.hr.rocket-skates`, `exe.acme.hr.tunnel-painting`, `exe.globex.hr.talent-acquisition` |
| `social` | `exe.globex.social.doomsday-ux`, `exe.globex.social.talent-acquisition` |
| `director` | `Preparing` while its start restores the catalog, then `Free` |

Every tenant is `Active` and has no read error. The Director's start also clears the two expiry dates of the set in the stage, once.

**If a machine is not accepted**, its service says so in one of these ways:

| Service | Shows |
| --- | --- |
| An application | `503` `PlatformUnavailable`. The `detail` tells the two cases apart: "The platform did not let the application read. Its machine is missing or may not read here." (the platform answered `401` or `403`), or "The platform did not answer. The application keeps asking." |
| The Director, refused by the platform | The stage is `Free`, and every scenario is `"available": false` with "The platform no longer lets the Director write, so nothing can be played." It stays so until the Director starts again: restart it after the fix, as below |
| The Director, without an answer | The stage stays `Preparing`; the Director tries again every 15 seconds |

The console log of the service has the status and the code (`az containerapp logs show`, as in step 5). The API logs why, with the machine id and never the token: Application Insights `prod-2s-api-appi`, **Logs**:

```kusto
traces | where timestamp > ago(30m) and message has "<machine id>" | project timestamp, message
```

The usual causes: the issuer without its trailing slash, the client id of the identity as the subject, `Federated` not in the policy, or an identity that is not assigned while the application requires an assignment (step 5). Fix the rule with `sform account machine rules <machine id> --issuer entra --audience <audience> --subject <object id> -p $project`.

**The API's reason "the token lives N seconds, longer than 86700"** is none of these. The identity's tokens live longer than the 86,700 seconds [expected](#what-is-not-verified-yet), and N is their `exp - iat`. Run the issuer command of step 6 again with N as `--max-lifetime`, up to 90,000, the largest maximum that the API takes; a token that lives longer cannot be exchanged. Then restart the Director, as below, and correct the 86,700 of this runbook and of [Azure managed identity](../Storyteller/authentication.md#azure-managed-identity).

**After a fix, restart the Director.** The applications take a fix with their next read. The Director does not: a refusal closes its stage until the process starts again. By itself it tries again only once, 90 seconds after its start. It does not start anew while it is awake either, and the check keeps it awake: every application that is asked asks the Director for its stage. So after a fix of the writer's rule, the policy or the issuer:

```powershell
az containerapp revision list -g prod-2sx-eusec-rg -n prod-2sx-director-ca --query "[?properties.active].name" -o tsv
az containerapp revision restart -g prod-2sx-eusec-rg -n prod-2sx-director-ca --revision <the active revision>
```

Then repeat the check: the stage is `Preparing` for a moment, then `Free`, and the ten scenarios are available.

## 8. WorkOS, the API's CORS origin, DNS and the custom domain [S7.3]

The SPA signs visitors in with the admin UI's WorkOS application: a second application would need Multiple Applications in production and a second audience in the API [S1].

**WorkOS dashboard, environment Production**, under **Redirects** of the application `2S Platform`:

| Setting | Add | Note |
| --- | --- | --- |
| Redirect URIs | `https://exhibition.2s.42for.net/callback` | |
| Sign-out URIs | `https://exhibition.2s.42for.net/` | not the default: the admin UI's `https://app.2s.42for.net/login` stays the default |
| CORS allowed origins | `https://exhibition.2s.42for.net` | |

Nothing else: no new application, no change of the JWT template, no permission.

**The API's CORS origin.** `parameters/prod.bicepparam` sets `additionalCorsOrigins = ['https://exhibition.2s.42for.net']` since the merge. A run of the platform's template writes it, with both `PLATFORM_OWNER_*` variables, and not while a deployment of the MCP server's workflow runs or waits:

```powershell
$env:PLATFORM_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
az deployment sub what-if --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam `
  --exclude-change-types NoChange Ignore
```

**Expect** only `~ Microsoft.Web/sites/prod-2s-api-fa`: `siteConfig.cors.allowedOrigins` gets `https://exhibition.2s.42for.net` after `https://app.2s.42for.net`; nothing else beyond the usual noise of the production runbook. No change at all means that an earlier run of `main.bicep` wrote it already. **Stop** on any change of the app settings. Then:

```powershell
az deployment sub create --name prod-2s-main --location swedencentral `
  --template-file main.bicep --parameters parameters/prod.bicepparam
az functionapp cors show -g prod-2s-eusec-rg -n prod-2s-api-fa --query allowedOrigins -o tsv
curl.exe -sI -X OPTIONS -H "Origin: https://exhibition.2s.42for.net" -H "Access-Control-Request-Method: GET" `
  https://api.2s.42for.net/api/v1/auth/configuration   # Access-Control-Allow-Origin: https://exhibition.2s.42for.net
```

**DNS.**

```powershell
az deployment sub show --name prod-2sx-main --query properties.outputs.dnsRecords.value -o table
```

In the zone `42for.net` (TTL 300 s until everything works), straight to the app, with no proxy in between:

| Name | Type | Value |
| --- | --- | --- |
| `exhibition.2s` | CNAME | `<…>.azurestaticapps.net` (output) |

```powershell
Resolve-DnsName exhibition.2s.42for.net -Type CNAME -Server 1.1.1.1
```

The five backends keep their default host names: only the SPA is user-facing.

**The custom domain.** In `parameters/prod.exhibition.bicepparam`, once the record resolves:

```bicep
param bindCustomDomain = true
```

Commit through a pull request, pull `main`, then the what-if of step 5. **Expect** only `+ Microsoft.Web/staticSites/prod-2sx-app-swa/customDomains/exhibition.2s.42for.net` with `validationMethod` `cname-delegation`. Then the `create` command of step 5; the certificate takes a few minutes.

```powershell
az staticwebapp hostname list -g prod-2sx-eusec-rg -n prod-2sx-app-swa --query "[].{name:name, status:status}" -o table   # Ready
curl.exe -sI https://exhibition.2s.42for.net   # TLS works; the content comes in step 10
```

Setting `bindCustomDomain` back to `false` later does not unbind the domain: a run does not delete it.

## 9. The GitHub environment [S7.3]

```powershell
gh auth login                                             # an admin of akobr/mono.me
./scripts/Set-ExhibitionGitHubEnvironment.ps1 -DeploymentClientId '<$deployment.ClientId of step 4>'
gh variable list --repo akobr/mono.me --env prod.42.Platform.Exhibition
gh secret list --repo akobr/mono.me --env prod.42.Platform.Exhibition
```

It creates `prod.42.Platform.Exhibition` (required reviewer you, deployment branch `main` only), sets 18 variables from the outputs of `prod-2sx-main`, and pipes the Static Web App's deployment token into the secret `AZURE_STATIC_WEB_APPS_API_TOKEN` without printing it.

| Variables | From |
| --- | --- |
| `AZURE_CLIENT_ID` | `-DeploymentClientId` |
| `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP` | the outputs `tenantId`, `subscriptionId`, `resourceGroupName` |
| `AZURE_DIRECTOR_APP_NAME`, `AZURE_CAD_APP_NAME`, `AZURE_CRM_APP_NAME`, `AZURE_HR_APP_NAME`, `AZURE_SOCIAL_APP_NAME` | `services.<service>.appName` |
| `API_BASE_URL`, `ADMIN_URL` | `apiBaseUrl`, `adminUrl` |
| `DIRECTOR_URL`, `APP_CAD_URL`, `APP_CRM_URL`, `APP_HR_URL`, `APP_SOCIAL_URL` | `services.<service>.url` |
| `AUTH_LOCAL_STORAGE_SESSION` | `authLocalStorageSession`: `true` without a custom AuthKit domain |
| `AUTH_API_HOSTNAME` | `authApiHostname`: empty without a custom AuthKit domain, and then **not written** |
| `ENVIRONMENT_NAME` | `production` |

**Check** in **Settings → Environments → prod.42.Platform.Exhibition**: the reviewer, the branch, the variables and the secret. And the identity's roles:

```powershell
az role assignment list --assignee '<$deployment.PrincipalId>' --all --query "[].{role:roleDefinitionName, scope:scope}" -o table
```

Expect five rows, Container Apps Contributor on one app each, and nothing else.

Run the script again whenever a run of `exhibition.bicep` changed an output.

## 10. `PLATFORM_EXHIBITION_DEPLOY` and the first deployment [S7.2]

Until now a push to `main` built and deployed nothing. Turn the deployment on:

```powershell
gh variable set PLATFORM_EXHIBITION_DEPLOY --repo akobr/mono.me --body true
```

Run the workflow **Platform.Exhibition** by hand on `main` and **approve** its deployment to `prod.42.Platform.Exhibition`. The job `deploy` does this, in order:

1. **It checks** that the environment has every variable and the secret, and that the job `images` gave each of the five images by its digest. A missing one is named, and nothing changes.
2. **It writes the SPA's configuration** into the build that the job `ui` of the same run checked and kept as the artifact `exhibition-ui-dist`: `app-config.json`, and the origins of the CSP. A missing or relative address stops the job here, before any service changes. The job itself runs no `npm install`.
3. **It updates `cad`, `crm`, `hr` and `social`**, one after the other: `az containerapp update --image <digest> --no-wait` with a revision suffix of the run (`gh<run id>-<attempt>`), a wait of at most 7 minutes for the new revision to be the latest ready one, and then `GET /` at the service's address, which must answer the service's name.
4. **It waits for a stage without a run**, at most five minutes, so that it does not cut a visitor's run off. Then it goes on anyway: a Director that stops puts its run back.
5. **It updates the Director** the same way.
6. **It uploads the SPA** to the Static Web App.

- **The first failing service stops the deployment.** That service goes back to the image that served before, when that is another one (a revision `…-rb`, awaited for 5 minutes). The services before it keep their new images, which passed their checks; the services after it, the Director and the SPA are not touched. So a failed run can leave new and old images side by side: fix the cause and run the workflow again.
- **The artifact lives 30 days.** An approval that comes later fails at the download, before anything changed: run the workflow again.
- **One deployment at a time.** A running one is never cancelled. A newer one that waits replaces an older waiting one: approve only the newest.

**Check** that the run is green, then:

```powershell
az containerapp list -g prod-2sx-eusec-rg --query "[].{name:name, image:properties.template.containers[0].image, ready:properties.latestReadyRevisionName}" -o table
curl.exe -s https://exhibition.2s.42for.net/app-config.json
```

Expect the images of the run by their digests (`…@sha256:…`), and an `app-config.json` with `apiBaseUrl`, `adminUrl`, `directorUrl`, the four `apps`, `"authLocalStorageSession": true` and `"environmentName": "production"`. It has no `authApiHostname` member: the step leaves an empty host name out, and the SPA reads a missing one the same way. The summary of the run has one line per service: what it runs, and as which revision.

From now on every push to `main` that touches the playground runs its checks, builds its images and waits for your approval to run them.

- **Don't run `exhibition.bicep` while a deployment of the workflow runs or waits for approval.** The template reads the running images and writes them back, so a run that overlaps an update can put an earlier image back.
- **`AuthorizationFailed` on `Microsoft.App/containerApps/write`** means that the role assignments of step 5 have not reached the identity yet: wait a few minutes and re-run the job.
- **A new revision of the Director** runs next to the old one for a short time. The new one repeats the restore of the catalog 90 seconds after its start [S4.2]; its stage is `Preparing` again for that moment, and a start then answers `409` `StageBusy`.

## 11. Acceptance, and the first week [S8]

`$services` is the output of step 5.

### Acceptance at go-live

**1. The federated token of each of the five machines.** The check of step 7, again after the first deployment: every application lists its tenants without a read error, and the Director is `Free` with ten available scenarios.

**2. A cold start.** Wait until an app has no replica, about 5 minutes after its last request plus the platform's own delay, then time the first answer:

```powershell
az containerapp replica list -g prod-2sx-eusec-rg -n prod-2sx-hr-ca -o table   # nothing
Measure-Command { curl.exe -s -o NUL "$($services.hr.url)/" } | Select-Object TotalSeconds

# The Director also restores the whole catalog at its start: the time until the stage is free.
$watch = [Diagnostics.Stopwatch]::StartNew()
do {
  $state = (Invoke-RestMethod "$($services.director.url)/api/stage").state
  '{0,5:N0} s  {1}' -f $watch.Elapsed.TotalSeconds, $state
  Start-Sleep -Seconds 2
} while ($state -ne 'Free')
```

Expect 10 to 30 seconds for the application. The SPA says that an application is waking up from 2 seconds on, and that it cannot be reached after 60. Note the Director's time: a visitor waits that long before the first **Start** after a pause. If it is too long, see `directorMinReplicas` in [The levers](#the-levers).

**3. A forged `X-Forwarded-For` moves no caller to another bucket, and two callers have two buckets.** An application allows 30 actions a minute per caller. The minute is a fixed window that starts with the caller's first action, so the three parts of this check must fit into one minute. Have a second public address ready before you start: Azure Cloud Shell (PowerShell) in a browser, or a machine on another network, with its command typed in.

Send 35 actions from one address, each with another forged address:

```powershell
$session = [guid]::NewGuid().ToString()
1..35 | ForEach-Object {
  (Invoke-WebRequest -Method Post -Uri "$($services.crm.url)/api/tenants/exe.acme.crm.rocket-skates/tickets" `
    -ContentType 'application/json' -Body '{"category":"failed-to-stop"}' -SkipHttpErrorCheck `
    -Headers @{ 'X-Exhibition-Session' = $session; 'X-Forwarded-For' = "203.0.113.$_" }).StatusCode
} | Group-Object | Select-Object Name, Count
```

Expect `200` 30 times and `429` 5 times. Only `200` means that the forged header picked the bucket: **stop**, and take the application out of service ([The levers](#the-levers)) until it is fixed. A `429` is a problem with the code `RateLimited`; it carries `Retry-After` and `retryAfterSeconds`, both `60`, and for a request of the SPA's origin the CORS headers.

That answer would be the same if all callers shared one bucket. So, right after the five `429`, send one action from the second address:

```powershell
# At the second address. $crm is $services.crm.url of the first one.
$crm = '<the address of crm>'
(Invoke-WebRequest -Method Post -Uri "$crm/api/tenants/exe.acme.crm.rocket-skates/tickets" `
  -ContentType 'application/json' -Body '{"category":"failed-to-stop"}' -SkipHttpErrorCheck `
  -Headers @{ 'X-Exhibition-Session' = [guid]::NewGuid().ToString() }).StatusCode
```

Expect `200`. Then send one more from the first address, which shows that its minute was still running:

```powershell
(Invoke-WebRequest -Method Post -Uri "$($services.crm.url)/api/tenants/exe.acme.crm.rocket-skates/tickets" `
  -ContentType 'application/json' -Body '{"category":"failed-to-stop"}' -SkipHttpErrorCheck `
  -Headers @{ 'X-Exhibition-Session' = $session }).StatusCode
```

Expect `429`.

- **`429` at the second address** means that all callers share one bucket: **stop**, as for 35 times `200`.
- **`200` at the first address** means that its minute was over, so the `200` of the second address proves nothing: repeat the check.

**4. A run with a real visitor token.** Sign in at `https://exhibition.2s.42for.net` and copy the access token from a request to `api.2s.42for.net` (the browser's developer tools, **Network**, the `Authorization` header without `Bearer `). It lives 5 minutes. Never paste it into a website.

```powershell
$director = $services.director.url
(Invoke-WebRequest -Method Post -Uri "$director/api/runs" -ContentType 'application/json' -Body '{"scenario":"kaboom"}' -SkipHttpErrorCheck).StatusCode   # 401 without a token

$headers = @{ Authorization = "Bearer $(Read-Host -Prompt 'access token' -MaskInput)" }
$run = Invoke-RestMethod -Method Post -Uri "$director/api/runs" -ContentType 'application/json' -Body '{"scenario":"kaboom"}' -Headers $headers
$run.state                                                                    # Applying
Start-Sleep -Seconds 10
(Invoke-RestMethod "$director/api/stage").run | Select-Object scenario, state   # kaboom, Applied
(Invoke-RestMethod "$($services.crm.url)/api/tenants").tenants | ForEach-Object { "$($_.key) $($_.settings.tickets.prefix)" }
Invoke-RestMethod -Method Post -Uri "$director/api/runs/$($run.id)/restore" -Headers $headers   # 202
Remove-Variable headers
```

Expect `KABOOM` for the two Acme tenants and LairForce's own prefix for `exe.globex.crm.talent-acquisition`. After the restore the stage is `Free`, the run is the first of `recent` with the state `Restored`, and the prefix is `BOOM` again within a few seconds. The API's Application Insights shows the patches of `usg.acme.crm` by the writer machine, and no log holds the visitor's token.

**5. One scenario from the deployed SPA.** In a private window, open `https://exhibition.2s.42for.net` and walk the wizard: create an account or sign in, join the exhibition, open BoomDesk and file a ticket (`BOOM-000001`), then play the first scenario in the last step, watch the tickets turn `KABOOM-…`, and **Put it back**.

Walk it once with an account that is new to the platform (**Create an account**): only its join creates the account and accepts the agreements. The exhibition step then asks "How do you sign up?" and for the age above the button, and the line below it links the Customer License Agreement of `legalCustomerLicenseUrl`. Answer, join, and expect "You are in". In the admin UI, **Account** then lists the acceptance with "when you joined the exhibition". A join that answers "Joining the exhibition failed" with the API's sentence about `SignedUpAs` means that the SPA is older than the API's agreements: deploy the SPA of `main`. An account that exists is asked nothing here. Then:

- **Sign out** returns to the SPA's `/`. Landing on the admin UI's login page means that the sign-out URI of step 8 differs from what the SPA sends.
- The links to the admin UI open the stage, after one more click to sign in.
- The browser's console shows no CSP violation, and the network shows only the SPA, the API, the six services and WorkOS.

### The first week

Once a day, and after the first visitors:

**The API's requests.** Application Insights `prod-2s-api-appi`, **Logs**:

```kusto
requests | where timestamp > ago(7d) | summarize requests = sum(itemCount) by bin(timestamp, 1d) | order by timestamp asc
```

The playground's ceiling while idle is about 70,000 requests a day, if every application were asked without a pause: an application starts a read once nine tenths of its interval have passed, so 11 resolved reads in 27 seconds and four lists in 54. A list is several requests: the Solution twice, one page and one read per tenant, 22 for the four applications together. With the SPA open on every application it is about 60,000 a day. A day near that with few visitors means that a script holds the applications awake.

**The log volume against its cap.** Log Analytics `prod-2s-log` (0.15 GB a day), and the same query in `prod-2sx-log` (0.05 GB a day):

```kusto
// The hour (UTC) at which the cap resets, of each workspace its own:
// az monitor log-analytics workspace show -g <resource group> -n <workspace> --query workspaceCapping.quotaNextResetTime
let resetHour = 10;
Usage | where TimeGenerated > ago(8d) and IsBillable | summarize GB = round(sum(Quantity) / 1000, 3) by CapDay = bin(datetime_add('hour', -resetHour, StartTime), 1d) | order by CapDay asc
```

A workspace at its cap takes no more data until the cap resets (`prod-2s-log`: 10:00 UTC). Everything from that moment to the reset is missing, also in the count of the API's requests above.

**The database.** All organizations share 1000 RU/s:

```powershell
$cosmos = az cosmosdb show -g prod-2s-eusec-rg -n prod-2s-42fornet-cdb --query id -o tsv
az monitor metrics list --resource $cosmos --metric NormalizedRUConsumption --aggregation Maximum --interval PT1H `
  --start-time (Get-Date).ToUniversalTime().AddDays(-1).ToString('o') --query "value[0].timeseries[0].data[].maximum" -o tsv |
  Measure-Object -Maximum -Average
```

A maximum near 100 for hours means throttling. Lengthen the read intervals ([The levers](#the-levers)).

**The budgets.** The playground's own, and the platform's two, which also count it ([The cost](#the-cost)):

```powershell
az rest --url "https://management.azure.com/subscriptions/{subscriptionId}/resourceGroups/prod-2sx-eusec-rg/providers/Microsoft.Consumption/budgets/prod-2sx-budget?api-version=2026-06-01" --query "properties.{amount:amount, spent:currentSpend.amount}" -o json
foreach ($name in 'prod-2s-budget', 'prod-2s-mcp-budget') {
  az rest --url "https://management.azure.com/subscriptions/{subscriptionId}/providers/Microsoft.Consumption/budgets/$($name)?api-version=2026-06-01" --query "properties.{amount:amount, spent:currentSpend.amount}" -o json
}
```

**The members of the exhibition.** The wizard makes the join its call to action:

```powershell
sform account points get -p fourth-wall.toons-and-tyrants   # one line per member
```

Every join rewrites one document, which holds about 50 bytes per member and at most 2 MB. Thousands of visitors fit; a join fails with `500` at the limit ([access](../Storyteller/access.md#limits)).

**The stage.** `GET <director>/api/stage` is `Free` between runs, and its `recent` runs are `Restored`. A `Failed` run names the step and its error.

## 12. The go-live gate and the public pages [S9]

**The gate.** Without the custom AuthKit domain the SPA keeps its refresh token in `localStorage`, as the admin UI does: now on a second origin, and for visitors from the public. The [decisions](decisions.md#without-the-custom-authkit-domain-until-the-first-customer) accept that "only while the owner and testers are the only users". So before a public page links to the playground, one of these holds:

- the custom AuthKit domain is in place ([424-247](https://linear.app/424fun/issue/424-247/add-the-custom-authkit-domain-auth42fornet-before-the-first-customer)), with the steps of [Later](#later-changes-of-the-sign-in); or
- the owner extends that acceptance in `decisions.md`, in the same pull request as the pages, and says for whom and until when.

This runbook does not decide it. What stands against the risk meanwhile: `script-src 'self'`, no host beyond the six services and AuthKit, every value of a backend rendered as text, no telemetry, and **Sign out** in the header [S10].

**The public pages**, in one pull request, only after the acceptance checks pass and the gate is decided. A merge to `main` publishes them at once.

| File | Change |
| --- | --- |
| `docs/42for.net/platform/live-demo.md` | the playground as the way in: `exhibition.2s.42for.net`, the applications and the scenarios |
| `docs/42for.net/platform/road-map.md` | the item "A playground for the exhibition" moves from what is planned to what exists |
| `docs/2s.42for.net/site/index.html` | the home page's link to the exhibition leads to the playground |
| `docs/Platform/Deployment/decisions.md` | the paragraph "Not deployed yet" of the [playground's entry](decisions.md#the-exhibition-playground) goes; the acceptance of the gate, if that is the choice |
| `docs/Platform/Exhibition/exhibition.md` | the paragraph "The playground is not deployed yet" goes |
| `src/Platform/Deployment/README.md` | the sentence "Nothing of it is deployed yet" of the section "The exhibition playground" goes |

## The levers

From the mildest to the hardest. A change of the parameter file goes through a pull request, then the what-if and the create of step 5.

- **Read less often.** `additionalApplicationSettings` of the parameter file adds environment variables to the four applications: the intervals `Exhibition__Refresh__Idle__Configuration`, `Exhibition__Refresh__Idle__Tenants`, `Exhibition__Refresh__Live__Configuration` and `Exhibition__Refresh__Live__Tenants` ([the two read speeds](../Exhibition/exhibition.md#the-two-read-speeds)). A value is a `TimeSpan` text between one second and one hour; the defaults are `00:00:30`, `00:01:00`, `00:00:03` and `00:00:05`. A bare number is days to a `TimeSpan`, and stops the application at its start:

  ```bicep
  param additionalApplicationSettings = {
    Exhibition__Refresh__Idle__Configuration: '00:02:00'
    Exhibition__Refresh__Idle__Tenants: '00:05:00'
  }
  ```

  The what-if shows the new variables on the four apps. In a hurry, set a variable by hand first (`az containerapp update -g prod-2sx-eusec-rg -n prod-2sx-crm-ca --set-env-vars Exhibition__Refresh__Idle__Configuration=00:02:00`), then commit the same entry: the next run removes what the template does not know.
- **Fewer runs.** The Director's limits are `Director__Limits__SecondsBetweenStarts`, `Director__Limits__RunsPerVisitorPerHour`, `Director__Limits__RunsPerScenarioPerDay` and `Director__Limits__RunsPerDay` (20, 10, 20 and 100 by default; [limits](../Exhibition/exhibition.md#limits)). The template has no parameter for them: a variable set by hand on `prod-2sx-director-ca` lasts until the next run of `exhibition.bicep`.
- **Keep the Director up.** `directorMinReplicas = 1`: no cold start and no restore of the catalog before the first **Start** after a pause, for about 6 USD a month at the idle rate. `0` goes back.
- **Take one application out.** `az containerapp ingress disable -g prod-2sx-eusec-rg -n prod-2sx-<service>-ca` stops every request, and the app scales to zero after its cool-down. The SPA says that the application cannot be reached. A run of `exhibition.bicep` turns the ingress on again. At once: `az containerapp revision deactivate -g prod-2sx-eusec-rg -n prod-2sx-<service>-ca --revision <the active revision>` (`az containerapp revision list` names it), and `az containerapp revision activate` to start it again. A deployment of the workflow makes a new, active revision: set `PLATFORM_EXHIBITION_DEPLOY` to `false` for as long as the application stays out.
- **Stop the scenarios at once.** Delete the writer machine: `sform account machine delete <directorMachineId> -p fourth-wall.toons-and-tyrants`. The API reads the machine on every call, so the Director's next write is refused and the whole stage is unavailable: every scenario is `"available": false`, and a start answers `503`. The applications keep reading. A run that was on stage is not put back: see the next point. To start again, make a new writer (step 6), put its id into `directorMachineId`, and run the template: the Director's start restores the catalog.
- **Stop the reads at once.** Delete a reader machine the same way: its application reads nothing more. It shows its last snapshots as stale until its replica goes, and answers `503` from its next start on.
- **Stop everything.** [The way back](#the-way-back).

**Putting the stage back by hand.** The Director heals the stage itself: every start writes the baseline and restores the whole catalog, and writes that change nothing write nothing. So the first way is a restart:

```powershell
az containerapp revision list -g prod-2sx-eusec-rg -n prod-2sx-director-ca --query "[?properties.active].name" -o tsv
az containerapp revision restart -g prod-2sx-eusec-rg -n prod-2sx-director-ca --revision <the active revision>
```

Only when the Director cannot write, by hand, as the Owner. Your name then stands in the stage's versions for every visitor to read:

```powershell
$project = 'fourth-wall.toons-and-tyrants'
sform story config diff usg.acme.crm --view-to-compare default -p $project -v stage    # what differs from default
sform story config versions usg.acme.crm -p $project -v stage
sform story config restore usg.acme.crm --version <the version before the run> -p $project -v stage
sform story kv set globex.takeover.target 'East Coast' -p $project -v stage            # the one pair that a scenario changes
```

An annotation that a scenario changed (`cnt.acme.rocket-skates`, `exe.acme.crm.rocket-skates`, `sbt.acme`) goes back in the admin UI, in the stage: its history shows the value before. The values to put back are those of the data set `exhibit`, and [the catalog](../Exhibition/scenarios.md) lists each scenario's restore.

## The way back

The playground holds no data of its own but the view `stage`. Removing it, with the view, leaves the exhibition as it was before. **Never delete `stage` while the playground runs**: only the exhibition's organization and project are protected, and every application and the Director get `404 ViewDeleted` from then on, until the view is restored.

1. **The public pages** first, if they link to the playground (step 12, reversed).
2. **The deployments off:** `gh variable set PLATFORM_EXHIBITION_DEPLOY --repo akobr/mono.me --body false`.
3. **The DNS record** `exhibition.2s` goes before the Static Web App does: a CNAME that points at a deleted app's host name can be taken over by whoever gets that name.
4. **The resource group:** `az group delete -n prod-2sx-eusec-rg`. It takes the apps, the environment, the identities, the workspace, the Static Web App, the role assignments and the budget. `az deployment sub delete --name prod-2sx-main` removes the deployment's record.
5. **The machines and the issuer:** `sform account machine delete <id> -p fourth-wall.toons-and-tyrants` for the five, `sform account machine issuer delete entra -p fourth-wall.toons-and-tyrants`, and the policy back to what it was (`sform account machine machine-auth -k api-key -p fourth-wall.toons-and-tyrants`).
6. **The view:** `sform story views delete stage -p fourth-wall.toons-and-tyrants` (restorable until its purge starts, 14 days later; the purge removes everything in it).
7. **The Entra applications:** `az ad app delete --id <2S Exhibition Deployment>`, and `az ad app delete --id <2S Platform Machine Federation>` only if no other machine uses it.
8. **WorkOS:** remove the redirect URI, the sign-out URI and the CORS origin of step 8.
9. **The API's CORS origin:** `additionalCorsOrigins = []` in `parameters/prod.bicepparam`, a pull request, and a run of `main.bicep` (the what-if shows the origin removed).
10. **GitHub:** `gh api --method DELETE repos/akobr/mono.me/environments/prod.42.Platform.Exhibition`, and `gh variable delete PLATFORM_EXHIBITION_DEPLOY --repo akobr/mono.me`.
11. **The parameter file** back to a first run: `appsExist = false`, `bindCustomDomain = false`, the five machine ids and `exhibitionDeploymentPrincipalId` empty. A new budget can't start in a past month, so a later first run sets `exhibitionBudgetStartDate` to its own month.

The five packages on GitHub stay; delete them there if wanted.

## The cost

Decided with the spec [S7.4]; list prices of Sweden Central, November 2026.

**The playground's own.**

- **Nothing while nobody visits**, except what `prod-2sx-log` takes in. Its cap is 0.05 GB a day, because the free 5 GB a month is shared with the platform's workspace. Both workspaces at their caps every day would be 6 GB a month, one more than is free.
- **A visit** that opens two applications and plays scenarios for ten minutes keeps three or four apps warm for about fifteen minutes: about 0.02 to 0.03 USD. A warm app costs about 0.027 USD an hour (0.25 vCPU, 0.5 GiB). The MCP server's always-on replica uses the whole free grant of the subscription, so every warm second here is billed.
- **The ceiling of the compute** is all five apps warm all month: about 97 USD. Requests past the subscription's shared 2 million a month cost 0.40 USD per million, and no setting caps them.
- **`directorMinReplicas = 1`** adds about 6 USD a month at the idle rate.

**The budgets.**

- **`prod-2sx-budget`** is the resource group's: 10 a month, with emails at 50 % (the first one at 5) and 100 % of the actual cost and at 100 % of the forecast. Cost data can come up to three days late.
- **The platform's two budgets also count the playground's Container Apps.** `prod-2s-budget` is the whole subscription, and `prod-2s-mcp-budget` is the Container Apps cost of the whole subscription, not of the MCP server alone. So an email of the MCP server's budget can be the playground: read it next to `prod-2sx-budget`. Their amounts (`budgetAmount`, `mcpBudgetAmount` of `parameters/prod.bicepparam`) are the owner's to set; this runbook leaves them as they are.

**The platform's side.** The applications turn anonymous traffic into reads of the platform, bounded per application and not per visitor.

- **Idle**, with the SPA open on every application: 11 resolved reads in 30 seconds and four lists in 60, which are 22 requests (the Solution twice, one page and one read per tenant). That is about 0.7 requests a second, 60,000 a day. A caller that asks without a pause gets a read once nine tenths of an interval have passed: about 0.8 requests a second, 70,000 a day. Each resolved read is a full evaluation of about 40 point reads of Cosmos DB.
- **While the stage is live:** the same reads at the live intervals of 3 and 5 seconds, about 7 requests a second with the SPA and at most about 9. The stage is live during a run and for a minute after it, for the minutes that the Director's limits allow, and during each preparation of the stage and for a minute after it: about two minutes after every start of the Director.
- **Measured** once, on a local platform and before the pace of nine tenths: 0.73 requests a second idle and 7.7 while the stage was live, with every application asked without a pause. The ceilings of 0.8 and 9 are a ninth higher by the arithmetic, and not measured.
- **Against the platform's bounds**, the idle ceiling held for a whole day is a few percent of 1000 RU/s, but more than the API's log cap of 0.15 GB: about 0.09 GB of requests (1.4 KB each, not sampled), up to 0.09 GB of dependencies per busy instance (one a second), and the 0.02 GB of an API at rest ([telemetry](../Storyteller/telemetry.md#the-volume)). Held for a whole month it also uses up the free Flex Consumption grant, which the load test puts at about 1.8 million requests. These are calculated, not measured: look at the log volume in the first week.
- **A script can hold the idle ceiling.** Nothing but the read intervals bounds it: the rate limit per address protects a service's own CPU only. The first week's checks measure what really happens.

When an email comes, look at who is warm and how often:

```powershell
foreach ($name in 'director', 'cad', 'crm', 'hr', 'social') {
  $app = az containerapp show -g prod-2sx-eusec-rg -n "prod-2sx-$name-ca" --query id -o tsv
  $total = az monitor metrics list --resource $app --metric Requests --aggregation Total --interval PT1H `
    --start-time (Get-Date).ToUniversalTime().AddDays(-1).ToString('o') --query "value[0].timeseries[0].data[].total" -o json | ConvertFrom-Json
  '{0,-9} {1,8:N0} requests in the last 24 hours, in {2} of its hours' -f $name, ($total | Measure-Object -Sum).Sum, @($total | Where-Object { $_ }).Count
}
```

Requests in most hours of the day, with few visitors, are a script or a scanner. Then [the levers](#the-levers).

## Later: changes of the sign-in

The Director validates a visitor's token by the same issuer, audiences and keys as the API. So every change of the platform's AuthKit parameters is a change of both parameter files, in one pull request, and a run of both templates: `main.bicep` first, `exhibition.bicep` right after it. Between the two runs the Director refuses the tokens that the API accepts, and **Start** answers `401`.

- **The custom AuthKit domain** ([production runbook](runbook-azure-production.md#adding-the-custom-authkit-domain-before-the-first-customer)): `authKitDomain = 'auth.42for.net'` and `authKitCustomDomain = true` in both files. The what-if of `exhibition.bicep` shows `Director__Visitors__Issuer` → `https://auth.42for.net` on `prod-2sx-director-ca`, and nothing on the applications. Then run `Set-ExhibitionGitHubEnvironment.ps1` again (`AUTH_API_HOSTNAME` `auth.42for.net`, `AUTH_LOCAL_STORAGE_SESSION` `false`) and deploy the SPA again: a run of the workflow by hand, which also gives each of the five services a new revision of the image it runs. Check that the browser's `localStorage` on `exhibition.2s.42for.net` holds no refresh token. The Director reads its keys from `https://api.workos.com/sso/jwks/<client id>` with either issuer, as the API does; compare the key ids as the [MCP runbook](runbook-mcp-server.md#later-the-custom-authkit-domain) says.
- **Multiple Applications in WorkOS** ([production runbook](runbook-azure-production.md#enabling-multiple-applications-in-workos)): `authKitAudiences` lists the same values in both files at every step of that switch, the old audience next to the new one while WorkOS switches. The what-if of `exhibition.bicep` shows `Director__Visitors__Audiences__<n>`.
- **Going back to no custom domain** leaves `AUTH_API_HOSTNAME` in the GitHub environment, where it would win over `AUTH_LOCAL_STORAGE_SESSION`: `gh variable delete AUTH_API_HOSTNAME --repo akobr/mono.me --env prod.42.Platform.Exhibition`.
