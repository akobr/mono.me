# Cookbook: Create the Production Environment of the 2S Platform in Azure

This cookbook builds the production environment of the 2S Platform by hand, step by step, with the Azure CLI. It follows the spec [Azure Production Environment of the 2S Platform](specs/2026-11-09%20Azure%20Production%20Environment%20of%20the%202S%20Platform.md) and the answers in [Decisions That Cannot Be Changed Later](decisions.md). Steps 1–15 and the MCP server of step 17a are also Bicep templates and scripts in [`src/Platform/Deployment`](../../../src/Platform/Deployment/README.md) (spec, section 2); this cookbook stays the explanation of every setting and the checklist, and steps 16–17 are done by hand either way. The [runbook](runbook-azure-production.md) is the whole first deployment with the templates, in order, with every `what-if`. Build a new environment with one of the two, not a mix: the templates name the Flex plan `prod-2s-api-asp` and turn on site-scoped certificates when they create the Function App, which an app created by the CLI can't get later.

Work through the steps in order. Each step says what it creates, the commands, and how to check it. Steps marked **once** are never repeated; steps marked **irreversible** can't be undone without losing data or breaking clients.

## 0. Before you start

### What you need

| Need | Why |
| --- | --- |
| **Owner** of the subscription `prod-42fornet-sub`, and **Application Administrator** (or Global Administrator) in its Entra tenant | resources, role assignments, app registrations |
| Azure CLI 2.71 or newer (`az version`), logged in with `az login` | every command below; Flex Consumption options are in preview in the CLI |
| .NET 10 SDK (10.0.401+), Node.js 24 (the admin UI's `.nvmrc`), `npm` | building the API, DbCreator and the admin UI |
| Access to the DNS zone of `42for.net` | the records of step 12 |
| The WorkOS dashboard, **production** environment | step 13 |
| Sentry (EU, `de.sentry.io`) and PostHog (EU cloud) | step 14 |
| Admin of the GitHub repository `akobr/mono.me` | step 15 |

### Blockers in the code

These must be merged to `main` before step 16 (the first deployment of the code). The infrastructure (steps 1–15) can be built before.

- **[424-230](https://linear.app/424fun/issue/424-230/store-all-organizations-in-one-shared-cosmos-db-container-remove-the)**: one shared container `organizations` instead of a container per organization. **DbCreator must not run against the production account before it is merged**: the old code would create `org.*` containers, which the new code refuses.
- **The setting `MachineAuth:DisabledCredentialKinds`** (branch `feat/claude/azure-deployment`, spec [Turn Off Machine Credential Kinds per Deployment](../Storyteller/specs/2026-11-09%20Turn%20Off%20Machine%20Credential%20Kinds%20per%20Deployment.md)): production turns off the certificate machine kinds until mTLS exists.

### Names and values

Every name below was decided on 2026-11-09. Paste this block into the shell you run the steps in (bash; in PowerShell use `$NAME = "…"`):

```sh
SUBSCRIPTION="prod-42fornet-sub"
LOCATION="swedencentral"
RG="prod-2s-eusec-rg"

COSMOS="prod-2s-42fornet-cdb"
KV="prod-2s-42fornet-kv"
SA="prod2s42fornetsa"              # storage: lower-case letters and digits only
MI="prod-2s-api-mi"
FUNC="prod-2s-api-fa"
LAW="prod-2s-log"
APPI="prod-2s-api-appi"
SWA="prod-2s-app-swa"

API_HOST="api.2s.42for.net"
APP_HOST="app.2s.42for.net"
AUTH_HOST="auth.42for.net"
TRUST_DOMAIN="2s.42for.net"

OWNER_EMAIL="<owner email for the budget alerts>"
GITHUB_REPO="akobr/mono.me"
TAGS="product=2s-platform environment=prod managedBy=manual"
```

### Never do

- **Never delete or purge the Key Vault or one of its keys.** Every secret of a project is encrypted with that project's key in this vault; losing the key loses the secrets. Purge protection and a lock prevent it (step 7).
- **Never delete the Cosmos DB account.** The free tier can only be chosen when an account is created, and there is one per subscription (step 5).
- **Never run the Cosmos DB test suites against the production account**: they delete every database of the account they use.
- **Never copy production data to a development machine** (decision 15): the `core` container holds the signing key of Storyteller tokens and the machine certificate authority.
- **Never change `MachineAuth:TrustDomain` or the API domain after the first machine is created**: it rejects every token and breaks every federated machine.
- **Never turn on WorkOS user impersonation** in an environment that signs people in to 2S. The API refuses impersonation tokens, but other applications of the environment may not ([decisions](decisions.md#who-can-sign-in-as-a-user-the-workos-trust-boundary)).

## 1. Subscription (once)

1. Upgrade the free account to pay-as-you-go in the portal (**Subscriptions → the subscription → Upgrade**). The remaining credit and the 12-month free services stay. The upgrade lifts the Flex Consumption quota of free trials (15 cores) to the standard 250 cores.
2. Rename it to `prod-42fornet-sub` (**Subscriptions → Rename**).
3. Select it and register the resource providers:

```sh
az account set --subscription "$SUBSCRIPTION"
for p in Microsoft.Web Microsoft.App Microsoft.DocumentDB Microsoft.KeyVault Microsoft.Storage \
         Microsoft.Insights Microsoft.OperationalInsights Microsoft.ManagedIdentity Microsoft.Consumption \
         Microsoft.AlertsManagement; do
  az provider register --namespace "$p"
done
az provider list --query "[?registrationState!='Registered' && contains(namespace,'Microsoft.')].namespace" -o tsv | grep -E "Web|App|DocumentDB|KeyVault|Storage|Insights|OperationalInsights|ManagedIdentity|Consumption|AlertsManagement" || echo "all registered"
```

4. Check that Flex Consumption is offered in Sweden Central:

```sh
az functionapp list-flexconsumption-locations --query "[?name=='swedencentral'].name" -o tsv
```

It must print `swedencentral`. If it doesn't, stop: the region decision has to be revisited before anything else is created.

**Note:** 2S takes the subscription's only free-tier Cosmos DB account and its Flex Consumption free grant. Another 42for.net product in this subscription gets a paid Cosmos DB account, or a database in this one (decisions, open points).

## 2. Resource group and budget

```sh
az group create --name "$RG" --location "$LOCATION" --tags $TAGS
```

The budget (5 USD a month, alerts at 50, 80 and 100 % of the actual cost) is easiest in the portal: **Cost Management → Budgets → Add**, scope the subscription, amount 5, monthly, three alert conditions to `$OWNER_EMAIL`. Add one more alert at 100 % of the *forecasted* cost.

Check: `az group show --name "$RG" --query properties.provisioningState -o tsv` prints `Succeeded`.

## 3. User-assigned managed identity

The API's only identity. It reads the vault, the storage and (for BYOK) signs in to customers' tenants through a federated credential.

```sh
az identity create --resource-group "$RG" --name "$MI" --location "$LOCATION" --tags $TAGS
MI_ID=$(az identity show -g "$RG" -n "$MI" --query id -o tsv)
MI_CLIENT_ID=$(az identity show -g "$RG" -n "$MI" --query clientId -o tsv)
MI_PRINCIPAL_ID=$(az identity show -g "$RG" -n "$MI" --query principalId -o tsv)
echo "$MI_CLIENT_ID $MI_PRINCIPAL_ID"
```

Keep the three values; later steps use them.

## 4. Log Analytics and Application Insights

```sh
az monitor log-analytics workspace create --resource-group "$RG" --workspace-name "$LAW" \
  --location "$LOCATION" --retention-time 30 --quota 0.15 --tags $TAGS
LAW_ID=$(az monitor log-analytics workspace show -g "$RG" -n "$LAW" --query id -o tsv)

az monitor app-insights component create --app "$APPI" --resource-group "$RG" --location "$LOCATION" \
  --workspace "$LAW_ID" --kind web --application-type web --tags $TAGS
APPI_CS=$(az monitor app-insights component show -g "$RG" -a "$APPI" --query connectionString -o tsv)
```

`--quota 0.15` is the daily cap in GB, inside the 5 GB a month that Log Analytics gives for free. What the API sends there, and how to see more for a while, is in [telemetry](../Storyteller/telemetry.md). An availability test is **not** created (it is charged); Sentry's uptime monitor watches the API instead (step 14). During the credit period, `trial.bicep` tries one, with other paid services, and switches them off again ([runbook, "The paid services (424-245)"](runbook-azure-production.md#the-paid-services-424-245)).

## 5. Cosmos DB (once, irreversible)

The free tier is chosen here and only here: **an account created without it can never get it**, and the subscription allows one free-tier account. Create no other Cosmos DB account in this subscription before this one.

```sh
az cosmosdb create --resource-group "$RG" --name "$COSMOS" \
  --kind GlobalDocumentDB \
  --enable-free-tier true \
  --locations regionName="$LOCATION" failoverPriority=0 isZoneRedundant=false \
  --default-consistency-level Session \
  --backup-policy-type Continuous --continuous-tier Continuous7Days \
  --minimal-tls-version Tls12 \
  --tags $TAGS

az lock create --name "do-not-delete" --lock-type CanNotDelete --resource-group "$RG" \
  --resource-name "$COSMOS" --resource-type Microsoft.DocumentDB/databaseAccounts
```

- Provisioned throughput (the default capacity mode): the free tier does not apply to serverless.
- One region, no availability zones (zone redundancy is charged).
- Continuous backup with the 7-day tier is free.
- **No database is created here.** DbCreator creates the database `42.Platform.2S` with shared autoscale up to 1000 RU/s, and the containers `core` and `organizations` (step 16).

Check the free tier:

```sh
az cosmosdb show -g "$RG" -n "$COSMOS" --query "{freeTier:enableFreeTier, backup:backupPolicy.type, region:locations[0].locationName}" -o table
```

### 5a. Run the hierarchical partition key probe (once, before DbCreator)

While the account has no database yet, run the probe of [the cookbook of the probe](../Storyteller/cookbooks/hierarchical-partition-key-probe.md) (run 4). The probe (`src/Platform/Storyteller/scripts/hpk-probe/hpk-probe.cs`) and its cookbook come with [424-230](https://linear.app/424fun/issue/424-230/store-all-organizations-in-one-shared-cosmos-db-container-remove-the): until it is merged, run the commands below from a checkout of the branch `feat/424-230`, e.g. a worktree next to the repository:

```sh
git fetch origin feat/424-230
git worktree add ../mono.me-hpk-probe origin/feat/424-230
cd ../mono.me-hpk-probe        # afterwards: cd - && git worktree remove ../mono.me-hpk-probe
```

 Its database is then the only one, so its 1000 RU/s stay inside the free tier, and it deletes it at the end.

```sh
KEY=$(az cosmosdb keys list -g "$RG" -n "$COSMOS" --query primaryMasterKey -o tsv)
dotnet run src/Platform/Storyteller/scripts/hpk-probe/hpk-probe.cs -- \
  --endpoint "https://$COSMOS.documents.azure.com:443/" --key "$KEY" --label "Azure, Sweden Central"
unset KEY
```

Expect `19 passed, 0 failed`. Save the output and attach it to [424-230](https://linear.app/424fun/issue/424-230/store-all-organizations-in-one-shared-cosmos-db-container-remove-the): it gives the real request charges.

## 6. Storage account

The Functions host (timers, leases, the deployment package) and the export and import of views (blob container and queue `configuration-transfers`) use it. The app reaches it with the managed identity only.

```sh
az storage account create --resource-group "$RG" --name "$SA" --location "$LOCATION" \
  --sku Standard_LRS --kind StorageV2 --min-tls-version TLS1_2 \
  --allow-blob-public-access false --https-only true --tags $TAGS
SA_ID=$(az storage account show -g "$RG" -n "$SA" --query id -o tsv)

# the identity of the API, and you (to create the container with your Entra sign-in)
for role in "Storage Blob Data Owner" "Storage Queue Data Contributor" "Storage Table Data Contributor"; do
  az role assignment create --assignee-object-id "$MI_PRINCIPAL_ID" --assignee-principal-type ServicePrincipal \
    --role "$role" --scope "$SA_ID"
done
az role assignment create --assignee "$(az ad signed-in-user show --query id -o tsv)" \
  --role "Storage Blob Data Contributor" --scope "$SA_ID"

az storage container create --account-name "$SA" --name deployments --auth-mode login
```

Shared key access stays **on** until step 8 is finished: `az functionapp create` writes a connection string with the key while it creates the app. Step 8.4 switches the app to the identity and turns the key off.

## 7. Key Vault (once, irreversible)

One Premium vault for both the Standard keys (software) and the HSM keys of the projects. A Premium vault has no base fee; software keys cost the same as in Standard, and HSM keys cost only when a project allows the HSM level. The names keep the two kinds apart: `kek-…` for the Standard keys, `hsm-…` for the HSM keys (`KeyValues__Protection__Hsm__KeyNamePrefix` in step 8).

```sh
az keyvault create --resource-group "$RG" --name "$KV" --location "$LOCATION" \
  --sku premium --enable-rbac-authorization true \
  --enable-purge-protection true --retention-days 90 --tags $TAGS
KV_ID=$(az keyvault show -g "$RG" -n "$KV" --query id -o tsv)
KV_URI=$(az keyvault show -g "$RG" -n "$KV" --query properties.vaultUri -o tsv)

az lock create --name "do-not-delete" --lock-type CanNotDelete --resource-group "$RG" \
  --resource-name "$KV" --resource-type Microsoft.KeyVault/vaults

# the API: create keys and rotation policies, wrap and unwrap, read the secrets of its settings
for role in "Key Vault Crypto Officer" "Key Vault Crypto Service Encryption User" "Key Vault Secrets User"; do
  az role assignment create --assignee-object-id "$MI_PRINCIPAL_ID" --assignee-principal-type ServicePrincipal \
    --role "$role" --scope "$KV_ID"
done
# you
az role assignment create --assignee "$(az ad signed-in-user show --query id -o tsv)" \
  --role "Key Vault Administrator" --scope "$KV_ID"
```

**Purge protection can never be turned off** once it is on. That is the point.

Store the Cosmos DB connection string as a secret (the API connects with the account key for now; Entra RBAC for Cosmos DB is a later hardening):

```sh
COSMOS_CS=$(az cosmosdb keys list -g "$RG" -n "$COSMOS" --type connection-strings \
  --query "connectionStrings[?description=='Primary SQL Connection String'].connectionString | [0]" -o tsv)
az keyvault secret set --vault-name "$KV" --name cosmos-connection --value "$COSMOS_CS" --output none
unset COSMOS_CS
```

Check: `az keyvault show -n "$KV" --query "{purge:properties.enablePurgeProtection, rbac:properties.enableRbacAuthorization, sku:properties.sku.name}" -o table` prints `True True premium`.

**Rotating the Cosmos DB keys.** The secret holds one of the account's two keys and has no expiry (an expired secret would break the API's Key Vault reference). Rotate the key the API doesn't use, after moving the API to the other one, so the API never runs with a regenerated key. With the Bicep templates, the key in the secret is the parameter `cosmosConnectionKey` of `parameters/prod.bicepparam` (`primary` by default), and a run of `main.bicep` writes that key, so change the parameter, never the secret by hand:

1. Set `cosmosConnectionKey = 'secondary'`, commit, and run `main.bicep` (what-if: only `cosmos-connection` changes). By hand: write the secondary connection string (`--query "connectionStrings[?description=='Secondary SQL Connection String'].connectionString | [0]"` in the commands above).
2. Restart the Function App (`az functionapp restart -g "$RG" -n "$FUNC"`): Key Vault references without a version are cached for up to a day. Check that the API answers and Application Insights shows no Cosmos DB `401`.
3. Regenerate the primary key: `az cosmosdb keys regenerate -g "$RG" -n "$COSMOS" --key-kind primary`. Nothing uses it now.
4. To go back to the primary key (and rotate the secondary one next time), repeat 1–3 with `primary` and `--key-kind secondary`. Leaving the API on the secondary key is fine too; the parameter in the repository always says which key is in use.

## 8. Function App (the API)

### 8.1 Create it on Flex Consumption

```sh
az functionapp create --resource-group "$RG" --name "$FUNC" \
  --flexconsumption-location "$LOCATION" \
  --runtime dotnet-isolated --runtime-version 10.0 \
  --instance-memory 512 --maximum-instance-count 10 \
  --storage-account "$SA" \
  --deployment-storage-name "$SA" --deployment-storage-container-name deployments \
  --deployment-storage-auth-type UserAssignedIdentity --deployment-storage-auth-value "$MI_ID" \
  --assign-identity "$MI_ID" \
  --app-insights "$APPI" \
  --https-only true --tags $TAGS
FUNC_ID=$(az functionapp show -g "$RG" -n "$FUNC" --query id -o tsv)
FUNC_HOST=$(az functionapp show -g "$RG" -n "$FUNC" --query defaultHostName -o tsv)
echo "$FUNC_HOST"
```

- 512 MB instances, at most 10 (a cap on cost), **no always-ready instance** (almost nothing is billed when idle: only the purge's timer runs, every minute, within the [free grant](#18-costs-to-expect); cold starts of a few seconds are accepted for the MVP).
- The CLI names the Flex plan itself. The Bicep templates later name it `prod-2s-api-asp`.
- Incoming client certificates stay **off** (the default): mTLS comes in a later phase.

### 8.2 Platform settings

```sh
az functionapp config set -g "$RG" -n "$FUNC" --min-tls-version 1.2 --ftps-state Disabled
az resource update --ids "$FUNC_ID/basicPublishingCredentialsPolicies/scm" --set properties.allow=false
az resource update --ids "$FUNC_ID/basicPublishingCredentialsPolicies/ftp" --set properties.allow=false
# Key Vault references resolve with the user-assigned identity
az resource update --ids "$FUNC_ID" --set properties.keyVaultReferenceIdentity="$MI_ID"
az functionapp cors add -g "$RG" -n "$FUNC" --allowed-origins "https://$APP_HOST"
```

### 8.3 Application settings

The values of step 13 (WorkOS) are needed for the `Auth__AuthKit__*` settings; fill them in once step 13 is done, or come back to this command.

```sh
AUTHKIT_CLIENT_ID="<WorkOS production client id, client_…>"
AUTHKIT_AUDIENCE="https://$TRUST_DOMAIN"        # the aud of the JWT template of step 13
# Without the custom AuthKit domain (step 13, 424-247) the WorkOS API issues the user tokens, per client id;
# with it: AUTHKIT_ISSUER="https://$AUTH_HOST" AUTHKIT_DOMAIN="https://$AUTH_HOST"
AUTHKIT_ISSUER="https://api.workos.com/user_management/$AUTHKIT_CLIENT_ID"
AUTHKIT_DOMAIN="https://<subdomain>.authkit.app"
BYOK_CLIENT_ID="<application id of '2S Platform Customer Keys', step 11>"
SENTRY_API_DSN="<DSN of the Sentry project 2s-api, step 14>"

az functionapp config appsettings set -g "$RG" -n "$FUNC" --settings \
  AZURE_FUNCTIONS_ENVIRONMENT=Production \
  DOTNET_ENVIRONMENT=Production \
  AZURE_CLIENT_ID="$MI_CLIENT_ID" \
  "CosmosDb__Connection=@Microsoft.KeyVault(VaultName=$KV;SecretName=cosmos-connection)" \
  Auth__Provider=AuthKit \
  Auth__AuthKit__ClientId="$AUTHKIT_CLIENT_ID" \
  Auth__AuthKit__Issuer="$AUTHKIT_ISSUER" \
  Auth__AuthKit__Audience="$AUTHKIT_AUDIENCE" \
  Auth__AuthKit__AuthKitDomain="$AUTHKIT_DOMAIN" \
  Auth__AuthKit__DefaultUserScopes__0=User.Impersonation \
  Auth__TokenExchange__Enabled=false \
  MachineAuth__DefaultCredentialKind=ApiKey \
  MachineAuth__DisabledCredentialKinds__0=Certificate \
  MachineAuth__DisabledCredentialKinds__1=CertificateAndApiKey \
  MachineAuth__DisabledCredentialKinds__2=ClientCredentials \
  MachineAuth__IsCertificateHeaderFromClientAllowed=false \
  MachineAuth__TrustDomain="$TRUST_DOMAIN" \
  MachineAuth__Authority__Kind=Cosmos \
  MachineAuth__Federation__PublicBaseUrl="https://$API_HOST/api" \
  AzureKeyVaults__default="$KV_URI" \
  AzureKeyVaults__premium="$KV_URI" \
  KeyValues__Protection__Hsm__KeyNamePrefix=hsm- \
  KeyValues__Protection__Emulator=false \
  KeyValues__Protection__Byok__ClientId="$BYOK_CLIENT_ID" \
  KeyValues__Protection__Byok__ManagedIdentityClientId="$MI_CLIENT_ID" \
  APPLICATIONINSIGHTS_CONNECTION_STRING="$APPI_CS" \
  Sentry__Dsn="$SENTRY_API_DSN" \
  Legal__CustomerLicenseVersion=0.1 \
  Legal__CustomerLicenseUrl=https://42for.software/legal/customer-license-agreement \
  Legal__DataProcessingVersion=0.1 \
  Legal__DataProcessingUrl=https://42for.software/legal/data-processing-agreement \
  Legal__PrivacyPolicyUrl=https://42for.software/legal/privacy-policy \
  --output none
```

| Setting | Why |
| --- | --- |
| `AZURE_FUNCTIONS_ENVIRONMENT=Production` | the worker's host environment (it ignores `DOTNET_ENVIRONMENT`). Never `Development`: plain HTTP and the local-only settings are accepted there. A Debug build would not start here anyway: it starts only in `Development` and outside the hosting platforms ([authentication](../Storyteller/authentication.md#how-authkit-tokens-are-checked)) |
| `Auth__AuthKit__Issuer` | must equal the `iss` of WorkOS tokens: `https://api.workos.com/user_management/<client id>` (the client id of step 13) until the custom domain exists, then `https://auth.42for.net` |
| `Auth__AuthKit__Audience` | tokens must carry this `aud` (the JWT template, step 13): `https://2s.42for.net`, shared by every application of the environment (see "Open points") |
| `Auth__AuthKit__Audiences__<n>` | not set yet: the audiences of the 2S applications, which replace the single value; set them before WorkOS gets a second application (see "Open points") |
| `Auth__AuthKit__DefaultUserScopes__0` | every signed-in user gets `User.Impersonation`, and their roles decide the rest; without it (and without a permission map) every user gets `401` |
| `Auth__TokenExchange__Enabled=false` | no MCP server yet; [step 17a](#17a-the-mcp-server-container-apps-later) turns it on with the server as its actor |
| `MachineAuth__DisabledCredentialKinds__*` | no mTLS yet: projects can't enable certificate machines, issue shared certificates or limit their secrets to machines with a certificate. No client credentials either: they need AuthKit's M2M applications, and federated machines take their place (`disabledCredentialKinds` in `prod.bicepparam`, [424-458](https://linear.app/424fun/issue/424-458)). The API doesn't start with `Certificate` or `CertificateAndApiKey` on, unless `MachineAuth__Authority__Kind` is `KeyVault` and `MachineAuth__IsCertificateHeaderFromClientAllowed` is `true` ([the checks at the start](../Storyteller/authentication.md#the-machine-certificate-authority)) |
| `KeyValues__DisabledProtections__<n>` | not set: the deployment offers every secret level, as it has what each needs (`Hsm` the Premium vault, `Byok` the application of step 11.1, `Hyok` nothing, because the client encrypts). An entry turns a level off for every project (`disabledSecretLevels` in `prod.bicepparam`); the values are kept. Without a restart, the API's own configuration does it: [turning a machine kind or a secret level off](runbook-azure-production.md#turning-a-machine-kind-or-a-secret-level-off) |
| `Plans__Enabled`, `__IntroducedAt`, `__GraceDays` | not set: no plan decides what an organization can use, so each one has every feature of the deployment. The definitions and the first plans come before them, in this order: [turning the plans on](runbook-azure-production.md#turning-the-plans-on) |
| `MachineAuth__IsCertificateHeaderFromClientAllowed=false` | the API never reads `X-ARR-ClientCert`, so nobody can fake a certificate with it |
| `MachineAuth__TrustDomain`, `__Federation__PublicBaseUrl` | the issuer and audience of Storyteller tokens, and the token endpoint that federation rules pin; **final** (decisions 1 and 2) |
| `AzureKeyVaults__default`, `__premium` | both vault names of the API point at the one Premium vault |
| `KeyValues__Protection__Hsm__KeyNamePrefix=hsm-` | the HSM keys need names of their own in that one vault; with the prefix `kek-` of the Standard keys, the HSM level would take the project's software key. It is the default since [424-597](https://linear.app/424fun/issue/424-597), and stays set for a rollback to an older build, whose default is `kek-`: **never remove it** ([key-values](../Storyteller/key-values.md#the-hsm-level)) |
| `Sentry__Dsn` | the API reports its errors to the Sentry project `2s-api` (step 14), next to Application Insights; without it, nothing is sent ([error reporting](../Storyteller/error-reporting.md)) |
| `Exhibition__Organization`, `__Project`, `__Owner` | not set at first, so the deployment has no exhibition; added together after the seed of the exhibition (below) |
| `Legal__CustomerLicenseVersion`, `__CustomerLicenseUrl`, `__DataProcessingVersion`, `__DataProcessingUrl` | the [agreements](../Storyteller/access.md#agreements) a new account accepts, and an existing one is asked once: the versions of the published Customer License Agreement and Data Processing Agreement, and their URLs. All four or none: the API stops at its start with one to three of them, and asks for no agreements without them. `Legal__CustomerLicenseEffectiveFrom` and `Legal__DataProcessingEffectiveFrom` (`yyyy-MM-dd`, optional) say from when a version applies; a new version follows the runbook's [Publishing a new version of an agreement](runbook-azure-production.md#publishing-a-new-version-of-an-agreement) |
| `Legal__PrivacyPolicyUrl` | optional, only with the four: the privacy policy the clients link for a private person, who signs up without the Data Processing Agreement. Linked, not accepted, so it has no version |

The [step-up](../Storyteller/authentication.md#recent-sign-in-step-up) needs no setting: under AuthKit, secrets, role changes and machine credentials need a sign-in of the last 10 minutes. `Auth__StepUp__MaxAge` (a `TimeSpan`, e.g. `00:15:00`) changes the window, and `Auth__StepUp__Enabled=false` turns it off when a client cannot satisfy it; the templates set them through `stepUpMaxAgeSeconds` (60 to 86400, written as the `TimeSpan`) and `stepUpEnabled` ([decisions](decisions.md#can-change-any-time-no-need-to-decide-now)).

The [deletion](../Storyteller/access.md#deletion) of organizations, projects and views needs no setting either: a deleted target stays restorable until its purge starts, 14 days after the delete or within minutes after "Delete now"; the purge runs in the background (the timer `DeletionTimer`, every minute) and spends at most 200 of the free tier's 1000 RU/s while it runs. Two settings change that, and the API does not start with a value out of range:

| Setting | Default | Range | Why |
| --- | --- | --- | --- |
| `Deletion__RetentionDays` | `14` | 0–365 | the restore window; a new value applies to later deletions only |
| `Deletion__MaxRequestUnitsPerSecond` | `200` | 50–10000 | the purge's share of the account's throughput, for the whole deployment (one purge runs at a time) |

The templates set them through `deletionRetentionDays` and `deletionMaxRequestUnitsPerSecond` ([decisions](decisions.md#can-change-any-time-no-need-to-decide-now)). Operating the purge is in the runbook, [Operating the purge](runbook-azure-production.md#operating-the-purge). The API's identity deletes the keys of a purged project in the vault; Key Vault Crypto Officer (step 7) allows it.

Invitation emails need the WorkOS management key. When you want them, store it and add the setting:

```sh
# Store the key as the secret authkit-api-key without putting it on a command line: in the portal
# (the vault -> Objects -> Secrets -> Generate/Import), or with Az PowerShell's prompt (src/Platform/Deployment/README.md).
az functionapp config appsettings set -g "$RG" -n "$FUNC" --output none \
  --settings "Auth__AuthKit__ApiKey=@Microsoft.KeyVault(VaultName=$KV;SecretName=authkit-api-key)"
```

The exhibition is the demo project that the onboarding of the admin UI offers to a new user ([access](../Storyteller/access.md#exhibition)). It needs three settings: the organization and the project, and the id of the account that owns the project. The API offers the exhibition only while that account is the Owner of the project and no other account is its Administrator or Owner. Add the settings only after the project is seeded with that account as its owner, in the order of the runbook's [Turning the exhibition on](runbook-azure-production.md#turning-the-exhibition-on), and all three in one command: the API stops at its start with one or two of them, and with an owner that has white space around it.

```sh
az functionapp config appsettings set -g "$RG" -n "$FUNC" --output none --settings \
  Exhibition__Organization=fourth-wall \
  Exhibition__Project=toons-and-tyrants \
  Exhibition__Owner="<the account id of the seed's --owner>"
```

With the Bicep templates they are the parameters `exhibitionOrganization`, `exhibitionProject` and `exhibitionOwner` of `main.bicep`. The `Legal__*` settings are its parameters `legalCustomerLicenseVersion`, `legalCustomerLicenseUrl`, `legalDataProcessingVersion` and `legalDataProcessingUrl`, the two optional dates `legalCustomerLicenseEffectiveFrom` and `legalDataProcessingEffectiveFrom`, and the optional `legalPrivacyPolicyUrl`; a part of the four, or a date or the privacy policy without them, fails the deployment before anything is written.

### 8.4 Storage by identity, then the key off

```sh
az functionapp config appsettings set -g "$RG" -n "$FUNC" --output none --settings \
  AzureWebJobsStorage__accountName="$SA" \
  AzureWebJobsStorage__credential=managedidentity \
  AzureWebJobsStorage__clientId="$MI_CLIENT_ID"
az functionapp config appsettings delete -g "$RG" -n "$FUNC" --setting-names AzureWebJobsStorage
az storage account update -g "$RG" -n "$SA" --allow-shared-key-access false
```

`Backend.AzureStorage` reads the same `AzureWebJobsStorage` section (`accountName`, `clientId`), so the view exports use the identity too.

Check: `az functionapp config appsettings list -g "$RG" -n "$FUNC" --query "[?starts_with(name,'AzureWebJobsStorage')].name" -o tsv` prints the three `__` settings and no plain `AzureWebJobsStorage`.

## 9. Static Web App (the admin UI)

```sh
az staticwebapp create --resource-group "$RG" --name "$SWA" --location eastus2 --sku Free --tags $TAGS
SWA_HOST=$(az staticwebapp show -g "$RG" -n "$SWA" --query defaultHostname -o tsv)
SWA_TOKEN=$(az staticwebapp secrets list -g "$RG" -n "$SWA" --query properties.apiKey -o tsv)
echo "$SWA_HOST"
```

The location only holds the app's metadata (Static Web Apps offer Central US, East US 2, West US 2, West Europe and East Asia; Sweden Central isn't one, and West Europe refuses new tenants: https://aka.ms/locationineligible); the content is served from the global edge. The deployment token `SWA_TOKEN` goes to GitHub in step 15; don't keep it elsewhere.

## 10. Custom domains

Create the DNS records of step 12 first, then bind:

```sh
# API
az functionapp config hostname add -g "$RG" --webapp-name "$FUNC" --hostname "$API_HOST"
az functionapp config ssl create -g "$RG" -n "$FUNC" --hostname "$API_HOST"
THUMB=$(az functionapp config ssl show -g "$RG" --certificate-name "$API_HOST" --query thumbprint -o tsv)
az functionapp config ssl bind -g "$RG" -n "$FUNC" --certificate-thumbprint "$THUMB" --ssl-type SNI

# admin UI
az staticwebapp hostname set -g "$RG" -n "$SWA" --hostname "$APP_HOST"
```

Flex Consumption uses site-scoped certificates. When a CLI command above refuses on Flex, do the same in the portal: **Function App → Custom domains → Add custom domain**, certificate type "App Service Managed Certificate". The certificate is free and renews itself.

Check: `curl -sI "https://$API_HOST/api/v1/auth/configuration"` answers over TLS (a `404` or `503` is fine before step 16; a TLS error is not).

## 11. Entra app registrations (once)

### 11.1 `2S Platform Customer Keys` (BYOK)

A multi-tenant application with **no secret**: its credential is a federation with the API's managed identity. Customers consent to it and grant its service principal **Key Vault Crypto Service Encryption User** on their key.

```sh
TENANT_ID=$(az account show --query tenantId -o tsv)
BYOK_CLIENT_ID=$(az ad app create --display-name "2S Platform Customer Keys" \
  --sign-in-audience AzureADMultipleOrgs --query appId -o tsv)
az ad sp create --id "$BYOK_CLIENT_ID" --output none

cat > byok-fic.json <<EOF
{
  "name": "prod-2s-api-mi",
  "issuer": "https://login.microsoftonline.com/$TENANT_ID/v2.0",
  "subject": "$MI_PRINCIPAL_ID",
  "audiences": ["api://AzureADTokenExchange"],
  "description": "The managed identity of the 2S API (production)"
}
EOF
az ad app federated-credential create --id "$BYOK_CLIENT_ID" --parameters byok-fic.json
rm byok-fic.json
echo "$BYOK_CLIENT_ID"
```

Put `$BYOK_CLIENT_ID` into `KeyValues__Protection__Byok__ClientId` (step 8.3). Customers see the application's name and publisher when they consent: start **publisher verification** (a Microsoft Partner Network id) before the first BYOK customer, or they see an "unverified" warning.

A customer whose vault has a firewall needs a static egress IP of the platform. There is none in this phase (it needs a virtual network, Flex virtual network integration and a NAT gateway, about 35 USD a month): add it with the first such customer.

### 11.2 `2S Platform Deployment` (GitHub Actions)

The identity of the deployment workflows, with a federated credential for the GitHub environment `prod.42.Platform` (`<environment>.42.<area dotted path>`, decisions). No secret.

```sh
DEPLOY_CLIENT_ID=$(az ad app create --display-name "2S Platform Deployment" --query appId -o tsv)
DEPLOY_SP_ID=$(az ad sp create --id "$DEPLOY_CLIENT_ID" --query id -o tsv)

cat > deploy-fic.json <<EOF
{
  "name": "github-prod-42-Platform",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:$GITHUB_REPO:environment:prod.42.Platform",
  "audiences": ["api://AzureADTokenExchange"],
  "description": "GitHub Actions, environment prod.42.Platform"
}
EOF
az ad app federated-credential create --id "$DEPLOY_CLIENT_ID" --parameters deploy-fic.json
rm deploy-fic.json

az role assignment create --assignee-object-id "$DEPLOY_SP_ID" --assignee-principal-type ServicePrincipal \
  --role "Website Contributor" --scope "$FUNC_ID"                                  # deploy the API's code
az role assignment create --assignee-object-id "$DEPLOY_SP_ID" --assignee-principal-type ServicePrincipal \
  --role "Key Vault Secrets User" --scope "$KV_ID/secrets/cosmos-connection"         # DbCreator reads this secret only
az role assignment create --assignee-object-id "$DEPLOY_SP_ID" --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Data Contributor" --scope "$SA_ID/blobServices/default/containers/deployments"   # the Flex package
echo "client $DEPLOY_CLIENT_ID tenant $TENANT_ID subscription $(az account show --query id -o tsv)"
```

These roles are the least that deploying code needs. The identity gets nothing on the resource group: Contributor there would let it list the Cosmos DB keys, and Secrets User on the whole vault would let it read every secret directly. It is still trusted with the API's secrets: Website Contributor on the Function App lets it deploy code, and that code runs as the app's managed identity, which reads every secret of the vault: the deployment identity is trusted with all the secrets of the API. Protect it like the secrets: the GitHub environment `prod.42.Platform` with a required reviewer and the branch `main` only. Running the Bicep templates from a pipeline needs more (the resource group, the budget, locks and role assignments; spec, section 10).

## 12. DNS records (zone `42for.net`)

| Name | Type | Value | For |
| --- | --- | --- | --- |
| `api.2s` | CNAME | `$FUNC_HOST` (step 8.1) | the API |
| `asuid.api.2s` | TXT | `az functionapp show -g "$RG" -n "$FUNC" --query customDomainVerificationId -o tsv` | domain ownership for the Function App |
| `app.2s` | CNAME | `$SWA_HOST` (step 9) | the admin UI |
| `mcp.2s`, `asuid.mcp.2s` | CNAME, TXT | the MCP server's default host name and domain verification id (step 17a) | the MCP server, once it runs |
| `auth` | CNAME | the target WorkOS shows for the custom AuthKit domain (step 13) | AuthKit sign-in |
| | | any TXT/CNAME records WorkOS asks for | WorkOS domain verification |

Keep the TTL low (300 s) until everything works.

## 13. WorkOS production

In the WorkOS dashboard, environment **Production**:

1. **Custom domain** for AuthKit: `auth.42for.net`, with the DNS records WorkOS shows (step 12). This is the issuer the API checks (decision 4). **Production starts without it** (about 99 USD a month) and adds it before the first customer ([424-247](https://linear.app/424fun/issue/424-247/add-the-custom-authkit-domain-auth42fornet-before-the-first-customer)): until then the issuer is `https://api.workos.com/user_management/<client id>`, `Auth__AuthKit__AuthKitDomain` is the environment's `https://<subdomain>.authkit.app`, and the admin UI is built with `AUTH_LOCAL_STORAGE_SESSION=true` ([decisions](decisions.md#without-the-custom-authkit-domain-until-the-first-customer)).
2. **The 2S Platform is the default application** of the environment (**Applications**): name it `2S Platform`, and note its **client id** (`client_…`) for `Auth__AuthKit__ClientId` and `VITE_*` of step 15. Every later 42for.net product gets its own application in the same environment, not a new environment ([decisions](decisions.md#one-workos-environment-for-the-products-of-42fornet)): one login and one account everywhere.
3. **JWT template**, so tokens carry the audience and the profile fields the platform stores:

   ```json
   {
     "aud": "https://2s.42for.net",
     "email": {{ user.email }},
     "email_verified": {{ user.email_verified }},
     "name": "{{ user.first_name }} {{ user.last_name }}"
   }
   ```

   While no `Auth__AuthKit__Audiences__<n>` is set, `aud` must match `Auth__AuthKit__Audience`. Once the list is set, `aud` must match one of its entries: the API then ignores the single value. A match is ordinal on the trimmed setting, a trailing `/` may differ, and one value of an `aud` array is enough ([How AuthKit tokens are checked](../Storyteller/authentication.md#how-authkit-tokens-are-checked)). Don't create a second application in this environment before the API lists the 2S audiences ([runbook](runbook-azure-production.md#enabling-multiple-applications-in-workos)).
4. **Redirects** of the admin UI: redirect URI `https://app.2s.42for.net/callback`, sign-out URI `https://app.2s.42for.net/login`, allowed origin (CORS) `https://app.2s.42for.net`.
5. **CLI Auth** on, so `sform` can sign in with the device flow.
6. **Invitation link**: `https://app.2s.42for.net/invitations/accept` (and the management key of step 8.3 for the emails).
7. **Your own account**: sign up once in production. Its user id (`user_01…`) is `baseAccount__id` of DbCreator (step 16) and becomes the owner of the platform's first organization (decision 11).
8. **User impersonation off** (**Authentication → Features**, the default) and **one or two named dashboard members** with the least role and MFA, or SSO with MFA ([decisions](decisions.md#who-can-sign-in-as-a-user-the-workos-trust-boundary)).
9. **Multi-factor authentication: Required.** The [MFA policy](../Storyteller/authentication.md#mfa-policy) requires MFA in production for every sign-in without SSO, which is Magic Auth today: every user enrols a factor (TOTP) and gives it at sign-in, and SSO users get their MFA from their own identity provider. It is Required since 2026-11-17. The API cannot check MFA: its [step-up](../Storyteller/authentication.md#recent-sign-in-step-up) only needs a recent sign-in, which MFA then protects.

The checklist of the admin UI ([README](../../../src/Platform/ui.admin/README.md#workos-dashboard-checklist)) has the same items in more detail.

## 14. Sentry and PostHog

- **Sentry** (EU, `de.sentry.io`): two projects, both with the environment `production`:
  - `2s-admin-ui` (platform Vue): its DSN goes to `VITE_SENTRY_DSN`;
  - `2s-api` (platform .NET): its DSN goes to `sentryDsn` of `parameters/prod.bicepparam`, which `main.bicep` writes to the app setting `Sentry__Dsn` (step 8.3 by hand); commit it and run `main.bicep` again.

  Add an **uptime monitor** on `https://api.2s.42for.net/api/v1/auth/configuration` (expects 200). Turn on **spike protection** for the organization: both projects share the plan's errors, and a storm of one must not use them up. Give the client key of `2s-api` a **rate limit** (e.g. 100 events an hour): the API's own throttle is per instance and restarts with it.
- **PostHog** (EU cloud): the production project's token goes to `VITE_POSTHOG_PROJECT_TOKEN`, the host is `https://eu.i.posthog.com`.
- **From the platform instead:** without `VITE_SENTRY_DSN` and the PostHog variables, the admin UI takes these settings from the API (`Clients:AdminUi`, [the clients](../Storyteller/own-configuration.md#the-clients)), and `VITE_TELEMETRY_ORIGINS` names their origins for the content security policy. Production keeps the variables until the API reads its own configuration there ([runbook](runbook-azure-production.md#the-apis-own-configuration), step 5 hands them over).

The API reports its errors to `2s-api` and keeps them in Application Insights. Its events carry the route template, the environment and the release, never a request, a token or a value ([error reporting](../Storyteller/error-reporting.md)).

## 15. GitHub environment `prod.42.Platform`

In the repository settings, **Environments → New environment → `prod.42.Platform`**: required reviewer the owner, deployment branch `main` only.

| Kind | Name | Value |
| --- | --- | --- |
| variable | `AZURE_CLIENT_ID` | `$DEPLOY_CLIENT_ID` (step 11.2) |
| variable | `AZURE_TENANT_ID` | `$TENANT_ID` |
| variable | `AZURE_SUBSCRIPTION_ID` | the id of `prod-42fornet-sub` |
| variable | `AZURE_RESOURCE_GROUP` | `prod-2s-eusec-rg` |
| variable | `AZURE_FUNCTIONAPP_NAME` | `prod-2s-api-fa` |
| variable | `AZURE_KEYVAULT_NAME` | `prod-2s-42fornet-kv` |
| variable | `AZURE_MCP_APP_NAME` | `prod-2s-mcp-ca`, once the MCP server exists (step 17a) |
| variable | `STORYTELLER_BASE_ACCOUNT_ID` | your WorkOS production user id |
| variable | `VITE_API_BASE_URL` | `https://api.2s.42for.net/api` |
| variable | `VITE_AUTH_API_HOSTNAME` | empty until the custom AuthKit domain exists; then `auth.42for.net` |
| variable | `VITE_AUTH_LOCAL_STORAGE_SESSION` | `true` until the custom AuthKit domain exists; then remove it |
| variable | `VITE_ENVIRONMENT_NAME` | `production` |
| variable | `VITE_SENTRY_DSN` | step 14 |
| variable | `VITE_POSTHOG_PROJECT_TOKEN`, `VITE_POSTHOG_HOST` | step 14 |
| variable | `VITE_TELEMETRY_ORIGINS` | none; the origins of the telemetry settings, separated by spaces, when the platform sets them (step 14) |
| **secret** | `AZURE_STATIC_WEB_APPS_API_TOKEN` | `$SWA_TOKEN` (step 9) |

The API deploys from its workflow, `Platform.Storyteller.Api.Functions.yml` (16.1); a workflow for the infrastructure (spec section 10) is written separately.

## 16. First deployment (after the blockers are merged)

Run from a clean checkout of `main`, with 424-230 and the setting of the certificate kinds merged.

Deploy the admin UI (16.3) together with the API (16.1), or first, whenever the API brings the [step-up](../Storyteller/authentication.md#rollout-of-the-step-up) for the first time: an admin UI from before it answers the step-up with a plain sign-in redirect, which keeps the old sign-in, and nobody gets through to secrets, roles or machines.

### 16.1 The API

The workflow `Platform.Storyteller.Api.Functions.yml` does this on every merge to `main` that changes the API, after the approval of `prod.42.Platform`, and checks the result and rolls it back when the check fails, if the build before has a package of the workflow (one deployed by hand has none) ([runbook, phase 11.1](runbook-azure-production.md#111-the-api), [spec](specs/2026-12-06%20Deploy%20the%20Storyteller%20API%20from%20GitHub.md)). Its check needs, besides the variables of step 15, a smoke configuration with a Standard secret (the project `42dotnet.deploy-check`, for nothing else) and a read-only machine: the variable `STORYTELLER_SMOKE_KEY` and the secret `STORYTELLER_SMOKE_API_KEY` (optionally `STORYTELLER_SMOKE_PROPERTY` and `SENTRY_ORGANIZATION`). They need a running API, database and admin UI, so the first deployment of a new environment is the one below, by hand; after 16.2 and 16.3 set up the smoke check (runbook, phase 11.1, "Before the first run"), and from then on the workflow deploys. By hand, also when GitHub can't:

Always a Release build: a Debug build (`DEV_AUTH`) skips the checks of users and refuses to start here, so the Function App would serve nothing.

```sh
dotnet publish src/Platform/Storyteller/Api.Functions/src -c Release -o .publish/api
# the time of the build for GET v1/health/build (the commit is compiled in)
printf '{"Commit":"%s","BuiltAt":"%s"}\n' "$(git rev-parse HEAD)" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" > .publish/api/build.json
(cd .publish/api && zip -r ../api.zip .)
az functionapp deployment source config-zip -g "$RG" -n "$FUNC" --src .publish/api.zip
```

### 16.2 The database (DbCreator, once per schema change)

DbCreator creates the database `42.Platform.2S` (shared autoscale up to 1000 RU/s), the containers `core` and `organizations` (both with TTL on and no default expiry; an existing `core` gets it on the next run, so its [access audit](../Storyteller/access-audit.md) records expire), and seeds the organization `42dotnet` with you as its owner. It then seeds the built-in data set `core`, the platform's own annotations of `42dotnet`, through the services of the API as the `System` actor; a later run finds it seeded already ([data sets](../Storyteller/data-sets.md)).

```sh
export CosmosDb__Connection="$(az keyvault secret show --vault-name "$KV" --name cosmos-connection --query value -o tsv)"
export baseAccount__id="<your WorkOS production user id, user_01…>"
export CosmosDb__ShouldAcceptAnyCertificate=false   # app.config.json accepts any certificate (the local emulator's)
export stagingSeed__enabled=false
dotnet run --project src/Platform/Storyteller/DbCreator/src -c Release
unset CosmosDb__Connection CosmosDb__ShouldAcceptAnyCertificate
```

`app.config.json` of DbCreator points at the local emulator and sets `shouldAcceptAnyCertificate: true` for its self-signed certificate; the environment variables override both, so the production run checks the certificate of Cosmos DB. Never set `stagingSeed__enabled=true` here: it seeds the AuthKit staging test accounts.

### 16.3 The admin UI

The UI installs the TypeScript SDK from its folder (`file:../../Storyteller/sdk.typescript/src`), so the SDK is built first, as in `.github/workflows/Platform.UI.Admin.yml`. One build serves every environment: `build/write-environment-config.ts` writes `dist/app-config.json` and resolves the CSP placeholders (`__API_ORIGIN__`, `__AUTH_HOSTNAME__`, `__SENTRY_ORIGIN__`, `__POSTHOG_ORIGIN__`) of `dist/staticwebapp.config.json` for this deployment.

```sh
(cd src/Platform/Storyteller/sdk.typescript/src && npm ci && npm run build)
cd src/Platform/ui.admin/src
npm ci
npm run build
unset AUTH_API_HOSTNAME   # no custom AuthKit domain yet; with it: export AUTH_API_HOSTNAME="$AUTH_HOST" and no AUTH_LOCAL_STORAGE_SESSION
API_BASE_URL="https://$API_HOST/api" AUTH_LOCAL_STORAGE_SESSION=true ENVIRONMENT_NAME=production \
SENTRY_DSN="<dsn>" POSTHOG_PROJECT_TOKEN="<token>" POSTHOG_HOST="https://eu.i.posthog.com" RELEASE="$(git rev-parse HEAD)" \
  node build/write-environment-config.ts
grep -cE "__(API_ORIGIN|AUTH_HOSTNAME|SENTRY_ORIGIN|POSTHOG_ORIGIN|TELEMETRY_ORIGINS)__" dist/staticwebapp.config.json   # must print 0
SWA_TOKEN=$(az staticwebapp secrets list -g "$RG" -n "$SWA" --query properties.apiKey -o tsv)   # also when step 9 was the templates
SWA_CLI_DEPLOYMENT_TOKEN="$SWA_TOKEN" npx @azure/static-web-apps-cli deploy ./dist --env production   # the token isn't an argument
unset SWA_TOKEN
cd -
```

The UI's `staticwebapp.config.json` gives the SPA fallback and the headers, with the CSP origins written by the step above.

## 17. Verify

| Check | How | Expected |
| --- | --- | --- |
| Discovery | `curl -s https://api.2s.42for.net/api/v1/auth/configuration` | `200`, `"Provider":"AuthKit"`, `"AuthKitDomain":"https://<subdomain>.authkit.app"` (the `authKitDomain` of `prod.bicepparam`; `https://auth.42for.net` only after the custom domain, step 13), `"StepUp":{"Enabled":true,"MaxAge":600}` |
| HTTPS only | `curl -sI http://api.2s.42for.net/api/v1/auth/configuration` | a redirect to HTTPS |
| CORS | `curl -sI -X OPTIONS -H "Origin: https://app.2s.42for.net" -H "Access-Control-Request-Method: GET" https://api.2s.42for.net/api/v1/auth/configuration` | `Access-Control-Allow-Origin: https://app.2s.42for.net` |
| Sign-in | open `https://app.2s.42for.net`, sign in with your production account | the organization `42dotnet` is listed |
| Containers | `az cosmosdb sql container list -g "$RG" -a "$COSMOS" -d 42.Platform.2S --query "[].name" -o tsv` | exactly `core` and `organizations` |
| Free tier | Cost Management after a day | Cosmos DB at 0 |
| Secrets | in the UI, create a project and a Standard secret | **Settings → Secrets** shows the project's key; `az keyvault key list --vault-name "$KV"` lists a `kek-…` key |
| HSM secrets | in the same project, after the Standard secret, allow HSM and create an HSM secret | **Settings → Secrets** shows two keys, `kek-…` and `hsm-…`; `az keyvault key show --vault-name "$KV" --name <hsm-…> --query "{type:key.kty, platform:attributes.hsmPlatform}"` answers `RSA-HSM` and `2` |
| Step-up | more than 10 minutes after signing in, reveal the secret in the UI; then `sform story kv get <key> --reveal` with a session older than 10 minutes | the UI asks to **Confirm it's you** and shows the value after the new sign-in; `sform` ends with `44` and `StepUpRequired` |
| MFA | once MFA is **Required** (step 13), sign in to the UI with Magic Auth | WorkOS asks for the second factor |
| Certificate kinds off | in **Settings → Machines**, enable `Certificate` | `400` "… is turned off in this deployment." |
| Timers | Application Insights, `requests` of the last hours with the name `KeyValueProtectionTimer` | a successful run every hour (it also succeeds when the maintenance of a project fails: the [runbook](runbook-azure-production.md) has the query for that) |
| Storage key off | `az storage account show -n "$SA" --query allowSharedKeyAccess` | `false` |
| Locks | `az lock list -g "$RG" -o table` | the Cosmos DB account and the vault |
| Uptime | Sentry | the monitor is green |
| Who can sign in | WorkOS dashboard as an Admin, every environment | impersonation off; the named members with their roles, each with MFA, or SSO enforced through an identity provider whose MFA is checked to be enforced (SSO alone is not enough); recorded in the ISO 27001 supplier notes |
| API errors | an invalid message on the queue `configuration-transfers` ([error reporting](../Storyteller/error-reporting.md#check-it-in-production)) | one event in `2s-api` with the transaction `queue ProcessViewTransfer`, the environment `production` and the API's release |

## 17a. The MCP server (Container Apps, later)

The [MCP server](../Storyteller/mcp.md) lets an AI assistant work with the platform as the signed-in person, at `https://mcp.2s.42for.net/mcp`. It is not part of the first deployment: the templates create it with `mcpEnabled` of `parameters/prod.bicepparam`, in the order of its own [runbook](runbook-mcp-server.md) (spec [Deploy the MCP Server to Azure Container Apps](specs/2026-11-17%20Deploy%20the%20MCP%20Server%20to%20Azure%20Container%20Apps.md)). This step says what they create and why; the commands do the same by hand. It assumes the API accepts only the audiences of the 2S applications ([424-239](https://linear.app/424fun/issue/424-239), `Auth__AuthKit__Audiences__<n>`).

| What | Name | Why |
| --- | --- | --- |
| Entra application | `2S Platform Token Exchange` | the audience `api://<app id>` of the server's actor tokens: it stands for the Storyteller exchange only, so its tokens are no credential anywhere else. No secret, no certificate, no redirect URI, v1 tokens |
| Managed identity | `prod-2s-mcp-mi` | the server's own identity, not the API's: it proves the server to the API as the actor `mcp` and has **no Azure role** (the API's identity reads every secret of the vault) |
| Container Apps environment | `prod-2s-cae` | workload profiles with the Consumption profile only: no base fee, scale to zero, the monthly free grant of Container Apps. No virtual network, no zone redundancy. Its console and system logs go to `prod-2s-log` through a diagnostic setting (the tables `ContainerAppConsoleLogs` and `ContainerAppSystemLogs`), under the workspace's daily cap, with no shared key of the workspace |
| Container App | `prod-2s-mcp-ca` | the server: 0.25 vCPU, 0.5 GiB, 1 to 3 replicas in production (`mcpMinReplicas = 1`; one more for every 20 concurrent requests; with `mcpMinReplicas = 0` the last one goes 300 seconds after the last request, `mcpCooldownSeconds`), external HTTPS ingress on port 8080, TCP probes (the health endpoints exist only in Development), single revision mode, the identity above, no secret |
| Image | `ghcr.io/akobr/2s-platform-mcp:<commit>` | built once per commit by the .NET SDK without a Dockerfile (chiseled Ubuntu, non-root, port 8080) by the workflow `Platform.Storyteller.Mcp.yml` on `main`, which deploys it by its digest; a public package, so the app pulls it without a credential |
| Custom domain | `mcp.2s.42for.net` | a free managed certificate of the environment, validated by the CNAME |
| Budget | `prod-2s-mcp-budget` | the subscription's Container Apps cost: in production 12 USD a month (`mcpBudgetAmount`; the always-on replica costs about 4–6 USD), the default 1 USD for scale to zero, whose cost is 0 inside the free grant (about 200 hours of a replica a month); alerts at 50 and 100 % of the actual cost and at 100 % of the forecast. With scale to zero every request wakes a replica for about 5.5 minutes, a scanner's too, and the first email means the grant is used up; with the replica always on it means more than its idle cost ([decisions](decisions.md#the-mcp-server), [runbook, phase 11](runbook-mcp-server.md#11-the-cost-of-the-mcp-server)) |

```sh
MCP_HOST="mcp.2s.42for.net"
CAE="prod-2s-cae"
MCP_APP="prod-2s-mcp-ca"
MCP_MI="prod-2s-mcp-mi"
AUTHKIT_DOMAIN="https://<subdomain>.authkit.app"      # the AuthKit domain of step 13 (https://auth.42for.net later)
MCP_IMAGE="ghcr.io/akobr/2s-platform-mcp:<commit>"    # the first build of Platform.Storyteller.Mcp.yml

# The audience of the actor tokens (scripts/New-TokenExchangeApplication.ps1 does the same, and checks it).
EXCHANGE_APP_ID=$(az ad app create --display-name "2S Platform Token Exchange" --sign-in-audience AzureADMyOrg --query appId -o tsv)
az ad app update --id "$EXCHANGE_APP_ID" --identifier-uris "api://$EXCHANGE_APP_ID"
az ad sp create --id "$EXCHANGE_APP_ID" --output none

# The server's identity, with no role.
az identity create -g "$RG" -n "$MCP_MI" -l "$LOCATION" --tags $TAGS --output none
MCP_MI_ID=$(az identity show -g "$RG" -n "$MCP_MI" --query id -o tsv)
MCP_MI_CLIENT_ID=$(az identity show -g "$RG" -n "$MCP_MI" --query clientId -o tsv)
MCP_MI_PRINCIPAL_ID=$(az identity show -g "$RG" -n "$MCP_MI" --query principalId -o tsv)

# The environment (the Consumption profile), and its logs into the workspace.
az containerapp env create -g "$RG" -n "$CAE" -l "$LOCATION" --enable-workload-profiles \
  --logs-destination azure-monitor --tags $TAGS --output none
az monitor diagnostic-settings create --name log-analytics \
  --resource "$(az containerapp env show -g "$RG" -n "$CAE" --query id -o tsv)" \
  --workspace "$(az monitor log-analytics workspace show -g "$RG" -n "$LAW" --query id -o tsv)" \
  --export-to-resource-specific true \
  --logs '[{"category":"ContainerAppConsoleLogs","enabled":true},{"category":"ContainerAppSystemLogs","enabled":true}]' --output none

# The server. The template also sets TCP startup, readiness and liveness probes on 8080.
az containerapp create -g "$RG" -n "$MCP_APP" --environment "$CAE" --workload-profile-name Consumption \
  --image "$MCP_IMAGE" --cpu 0.25 --memory 0.5Gi --min-replicas 1 --max-replicas 3 \
  --scale-rule-name http --scale-rule-http-concurrency 20 \
  --ingress external --target-port 8080 --transport auto \
  --user-assigned "$MCP_MI_ID" --revisions-mode single --tags $TAGS \
  --env-vars ASPNETCORE_ENVIRONMENT=Production Mcp__Provider=AuthKit \
    "Mcp__ResourceUrl=https://$MCP_HOST/mcp" "Mcp__Authentication__Issuer=$AUTHKIT_DOMAIN" Mcp__Authentication__Scope=openid \
    Mcp__Actor__Id=mcp Mcp__Actor__WorkloadIdentity__Kind=ManagedIdentity \
    "Mcp__Actor__WorkloadIdentity__Audience=api://$EXCHANGE_APP_ID" "Mcp__Actor__WorkloadIdentity__ClientId=$MCP_MI_CLIENT_ID" \
    "AZURE_CLIENT_ID=$MCP_MI_CLIENT_ID" Mcp__SecretTools__Enabled=false "Storyteller__BaseUrl=https://$API_HOST/api" \
    "Mcp__AdminUiUrl=https://$APP_HOST" \
  --output none
```

| Setting of the server | Value | Why |
| --- | --- | --- |
| `Mcp__Provider`, `Mcp__Authentication__Issuer` | `AuthKit`, the AuthKit domain | people sign in at the AuthKit domain, where MCP clients register themselves (dynamic client registration), not through the WorkOS API like the admin UI |
| `Mcp__ResourceUrl` | `https://mcp.2s.42for.net/mcp` | the `aud` every accepted token must carry (the resource indicator), and the base of the resource metadata |
| `Mcp__Authentication__Scope` | `openid` | dynamically registered clients get no WorkOS permission, and an environment-wide default scope would be in every token of every 42for.net product. The gate is the API: a person needs a Storyteller account, their roles decide every call, and a client that isn't trusted only reads (`UntrustedClientRestrictions` below) |
| `Mcp__Actor__*` | the actor `mcp`, the managed identity, `api://<exchange app id>` | the server proves itself to the API with a token of its identity; no secret exists |
| `Mcp__SecretTools__Enabled` | `false` | the API's actor withholds secrets (`NoSecretReveal`) |
| `Storyteller__BaseUrl` | `https://api.2s.42for.net/api` | the exchange and every call go to the API |
| `Mcp__AdminUiUrl` | `https://app.2s.42for.net` | the link of the tool `request_write_access`, under which a person allows an app to write ([write consent](../Storyteller/mcp.md#write-consent)). It has no effect while the API offers no write consents |

**The API** turns the exchange on and trusts the server as the actor `mcp` (the template writes these with `mcpEnabled`; by hand, add them to the settings of step 8.3):

```sh
az functionapp config appsettings set -g "$RG" -n "$FUNC" --settings \
  Auth__TokenExchange__Enabled=true \
  "Auth__TokenExchange__AdditionalIssuers__0__Issuer=$AUTHKIT_DOMAIN" \
  "Auth__TokenExchange__AdditionalIssuers__0__JwksUri=$AUTHKIT_DOMAIN/oauth2/jwks" \
  Auth__TokenExchange__Actors__0__Id=mcp \
  "Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Issuer=https://sts.windows.net/$TENANT_ID/" \
  "Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Subject=$MCP_MI_PRINCIPAL_ID" \
  "Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Audience=api://$EXCHANGE_APP_ID" \
  "Auth__TokenExchange__Actors__0__SubjectAudiences__0=https://$MCP_HOST/mcp" \
  Auth__TokenExchange__Actors__0__UntrustedClientRestrictions__0=ReadOnly \
  Auth__TokenExchange__Actors__0__UntrustedClientRestrictions__1=NoSecretReveal \
  --output none
```

| Setting of the API | Why |
| --- | --- |
| `Auth__TokenExchange__AdditionalIssuers__0__*` | MCP sign-ins come from the AuthKit domain, while the API's own issuer is the WorkOS API (until the custom domain, 424-247). The API exchanges such tokens and never accepts them on its routes. **With the custom domain** both issuers are `https://auth.42for.net`: the entry goes away in the same change, or the API doesn't start (the template drops it by itself) |
| `…__WorkloadIdentity__Issuer`, `__Subject`, `__Audience` | the v1 tokens of the identity: the tenant's v1 issuer, the identity's object id, the App ID URI. The API reads the keys through the issuer's discovery document |
| `…__SubjectAudiences__0` | the MCP resource URL, the only `aud` the actor may exchange. The API also refuses a token with it on its routes, so a leaked MCP token can't call the API directly. It stays out of `Auth__AuthKit__Audiences__<n>` |
| `…__UntrustedClientRestrictions__0`, `__1` | `ReadOnly` and `NoSecretReveal` for every MCP client outside `TrustedClientIds`, and for a sign-in that names no client: it reads what the person may read, changes nothing and reveals no secret. The template writes `mcpUntrustedClientRestrictions` (these two by default). It also accepts `ReadOnlyWithoutConsent` in place of `ReadOnly`, with which a person can allow one client to write in one project ([runbook](runbook-mcp-server.md#let-people-allow-an-app-to-write)), but not together with the custom AuthKit domain ([424-302](https://linear.app/424fun/issue/424-302/arch-production-turns-on-the-mcp-token-exchange-with-no-client-allow)) |
| `…__TrustedClientIds__<n>`, `…__AllowedClientIds__<n>`, `Auth__TokenExchange__DeniedClientIds__<n>` | none in a new environment (production trusts one client, the claude.ai connector `https://claude.ai/oauth/mcp-oauth-client-metadata`); the template writes `mcpTrustedClientIds`, `mcpAllowedClientIds` and `mcpDeniedClientIds` while they have entries. A trusted client gets the actor's own policy, the person's roles still without secrets (compared exactly; only clients with a Client ID Metadata Document of web redirects only, by the id the API recorded); with `AllowedClientIds`, every other client is refused (the switch for dynamically registered clients, whose ids are random); a denied client is refused for every actor (compared ignoring case; the switch for one client with a stable id). Every change restarts the API ([runbook](runbook-mcp-server.md#trust-a-client)) |
| (defaults) | `Scopes` `User.Impersonation`, `NoSecretReveal`, `AllowedClientIds` empty (MCP clients register dynamically; the API logs once at start that it accepts any client and which restrictions the untrusted ones get), 10-minute tokens, actor tokens up to 25 hours old (a managed identity token lives 24 hours and 5 minutes from its `iat`, and the platform caches it) |

**The custom domain:** the records `mcp.2s` (CNAME to the app's `properties.configuration.ingress.fqdn`) and `asuid.mcp.2s` (TXT, its `properties.customDomainVerificationId`) in the zone `42for.net` (step 12). A CAA record of the zone, if there is one, must allow `digicert.com`. Then `az containerapp hostname bind -g "$RG" -n "$MCP_APP" --hostname "$MCP_HOST" --environment "$CAE" --validation-method CNAME`. The template binds it with `mcpCustomDomain`: the host name with the binding type `Auto` and the managed certificate.

**The budget** is easiest in the portal, as in step 2: **Cost Management → Budgets → Add**, scope the subscription, the filter **Service name** (the meter category) `Azure Container Apps`, amount 12 with `mcpMinReplicas = 1` (1 with scale to zero), monthly, alerts at 50 and 100 % of the actual cost and at 100 % of the forecasted cost to `$OWNER_EMAIL`. The `az containerapp create` above leaves the cool-down at the platform's 300 seconds; the CLI sets `cooldownPeriod` only through `--yaml`, and it acts only with `--min-replicas 0` (scale to zero instead of production's always-on replica).

**WorkOS production** (step 13): dynamic client registration on, and the resource indicator `https://mcp.2s.42for.net/mcp`, the default one only if staging showed that it leaves the `aud` of the admin UI's tokens alone (runbook, phase 1).

**The deployment identity** (step 11.2) gets **Container Apps Contributor on the Container App only**, enough for `az containerapp update --image`, which PATCHes the containers and nothing else, so it needs no role on the environment or the server's identity: `az role assignment create --assignee-object-id "$DEPLOY_SP_ID" --assignee-principal-type ServicePrincipal --role "Container Apps Contributor" --scope "$(az containerapp show -g "$RG" -n "$MCP_APP" --query id -o tsv)"`. The workflow runs it with `--no-wait` and polls the app: the CLI's own wait reads an operation at subscription scope, where the identity has no role. The GitHub environment gets the variable `AZURE_MCP_APP_NAME` (step 15).

Check: `curl -s -i -X POST https://mcp.2s.42for.net/mcp` answers `401` with `WWW-Authenticate: Bearer resource_metadata="https://mcp.2s.42for.net/.well-known/oauth-protected-resource/mcp"`, and that document names the AuthKit domain and `openid`. The full verification is phase 9 of the runbook.

## 18. Costs to expect

| Item | Monthly |
| --- | --- |
| Cosmos DB (free tier, autoscale up to 1000 RU/s, under 25 GB) | 0 |
| Flex Consumption (within the free 100,000 GB-s and 250,000 executions; the purge's timer alone takes about 43,000 executions and, at the least billed time of 1 second each, 22,000 GB-s with 512 MB instances, 86,000 with 2,048 MB) | 0 |
| Static Web App Free | 0 |
| Storage account | under 1 USD |
| Key Vault (keys and operations; HSM keys only when a project allows them) | under 1 USD |
| Log Analytics, Application Insights (capped) | 0 |
| Sentry Developer (5k errors a month for both projects; the API sends at most 40 a day per instance) | 0 |
| Container Apps, the MCP server (step 17a: one replica always on, `mcpMinReplicas = 1`, at the idle rate between calls beyond the monthly free grant of 180,000 vCPU-seconds and 360,000 GiB-seconds; with scale to zero 0 USD only while it stays inside the grant (about 200 hours of a replica a month; more, e.g. a scanner's request every 5 minutes, about 7.60 USD); its logs under the workspace's cap; the managed certificate is free) | about 4–6 USD |
| **Total** | **about 4–7 USD** (0–2 USD with the MCP server scaled to zero and inside its free grant) |

What raises it: Cosmos DB throughput above 1000 RU/s, a second region or zone redundancy, an always-ready instance, a busy MCP replica (about 14 USD a month busy all the time, about 53 USD with three, plus 0.40 USD per million requests past 2 million, which no setting caps), HSM keys (about 1 USD per key a month), a NAT gateway (about 35 USD), a Managed HSM (thousands of USD). The budget of step 2 (5 USD) warns at 2.50 USD, so with the MCP server's replica always on its first alert comes every month; raise `budgetAmount` or scale the server to zero. The MCP server's budget of step 17a warns at 6 USD of Container Apps cost (`mcpBudgetAmount = 12`).

## 19. Open points (decide before or during the work)

- **The shared WorkOS environment** (step 13): decided, one environment and one WorkOS Application per product ([decisions](decisions.md#one-workos-environment-for-the-products-of-42fornet)). The JWT template's `aud` stays `https://2s.42for.net`. **Before a second product signs users in**, each API has to accept only its own audience: with WorkOS Multiple Applications enabled, tokens carry the `aud` of their application, and the 2S API accepts only the audiences of the 2S applications, `Auth__AuthKit__Audiences__<n>` ([424-239](https://linear.app/424fun/issue/424-239); the API reads them, the Bicep parameter `authKitAudiences` sets them). Enabling it changes the `aud` of every token, and WorkOS doesn't document the new value: WorkOS staging finds out what it is made of, and production lists its own value next to `https://2s.42for.net` while WorkOS switches, then drops the old value before the second application is created ([runbook](runbook-azure-production.md#enabling-multiple-applications-in-workos)). The issuer doesn't help: every application of the environment has the same one. So until then, a token another product gets for a user would also be accepted by the 2S API.
- **Invitations** route to the application they were sent from; invitations sent from the WorkOS dashboard go to the default application, the 2S Platform.
- **Publisher verification** of `2S Platform Customer Keys` (step 11.1), before the first BYOK customer.
- **The development environment** comes later as a new subscription (`dev-42fornet-sub`) from the same Bicep templates (spec, section 11), with WorkOS staging, its own trust domain and its own BYOK application.
