// Cookbook, step 8: the API on a Flex Consumption plan, .NET 10 isolated, 512 MB instances, at most 10 of them and no
// always-ready instance (nothing is billed when idle). It runs as the user-assigned identity only: storage, deployment
// storage and Key Vault references all use it, so no key of the storage account exists in any setting.
//
// The custom domain and its certificate are bound by domains.bicep (step 10). A PUT of the site keeps its host names.

param planName string
param appName string
param location string
param tags object

@description('The resource id of the API\'s managed identity.')
param identityId string

@description('The client id of the API\'s managed identity.')
param identityClientId string

param storageAccountName string
param storageBlobEndpoint string
param deploymentContainerName string

param appInsightsConnectionString string

param keyVaultName string
param keyVaultUri string
param cosmosSecretName string

@description('The host name of the API, e.g. api.2s.42for.net; final (decision 1).')
param apiHostName string

@description('The host name of the admin UI, the first CORS origin, e.g. app.2s.42for.net.')
param appHostName string

@description('Further CORS origins, each a whole origin, e.g. https://exhibition.2s.42for.net; empty leaves the admin UI as the only one.')
param additionalCorsOrigins string[]

@description('The AuthKit domain: the custom domain (e.g. auth.42for.net) or the environment\'s <subdomain>.authkit.app; empty leaves Auth__AuthKit__AuthKitDomain out.')
param authKitDomain string

@description('The trust domain of Storyteller tokens, e.g. 2s.42for.net; final (decision 2).')
param trustDomain string

@description('The WorkOS production client id (client_…); the setting is left out while it is empty.')
param authKitClientId string

@description('The aud of the WorkOS JWT template: the single audience, ignored by the API while authKitAudiences lists any.')
param authKitAudience string

@description('The audiences of the 2S WorkOS applications; empty leaves Auth__AuthKit__Audiences out.')
param authKitAudiences string[]

@description('Adds Auth__AuthKit__ApiKey as a reference to the secret authkit-api-key, set by hand in the vault.')
param authKitApiKeyEnabled bool

@description('The application id of the BYOK application; the setting is left out while it is empty (an empty value would be used as a client id).')
param byokClientId string

@description('The DSN of the Sentry project of the API (2s-api); the setting is left out while it is empty, and the API reports nothing.')
param sentryDsn string

@description('The organization of the exhibition project; the three Exhibition__ settings are left out unless all three parameters are set, or the organization and the owner with ownConfigurationEnabled (the pins), and the API then has no exhibition. main.bicep refuses anything else.')
param exhibitionOrganization string

@description('The exhibition project; empty with the pins, when the API\'s own configuration names it.')
param exhibitionProject string

@description('The id of the account that owns the exhibition project: the --owner of its seed.')
param exhibitionOwner string

@description('Writes the settings of the API\'s own configuration: its Federated machine on the user-assigned identity.')
param ownConfigurationEnabled bool

@description('The audience of the managed identity token, api://<application id of "2S Platform Machine Federation">; checked by main.bicep.')
param ownConfigurationAudience string

@description('The id of the API\'s Federated machine; checked by main.bicep.')
param ownConfigurationMachineId string

@description('The full key of the API\'s configuration.')
param ownConfigurationKey string

@description('STORYTELLER_REFRESH_INTERVAL; left out while empty (2 minutes, the provider\'s default).')
param ownConfigurationRefreshInterval string

@description('The current version of the Customer License Agreement; the four Legal__ settings are left out unless the two versions and the two URLs are all set, and the API then asks for no agreements. main.bicep refuses a part of them.')
param legalCustomerLicenseVersion string

@description('Where the clients link the Customer License Agreement: an absolute https URL.')
param legalCustomerLicenseUrl string

@description('Optional, yyyy-MM-dd: from when this version of the Customer License Agreement applies; written only with the four.')
param legalCustomerLicenseEffectiveFrom string

@description('The current version of the Data Processing Agreement.')
param legalDataProcessingVersion string

@description('Where the clients link the Data Processing Agreement: an absolute https URL.')
param legalDataProcessingUrl string

@description('Optional, yyyy-MM-dd: from when this version of the Data Processing Agreement applies; written only with the four.')
param legalDataProcessingEffectiveFrom string

@description('Optional: where the clients link the privacy policy for a private person, an absolute https URL; written only with the four.')
param legalPrivacyPolicyUrl string

@description('Auth__StepUp__Enabled, \'true\' or \'false\'; the setting is left out while it is empty, and the API decides (on under AuthKit).')
@allowed([
  ''
  'true'
  'false'
])
param stepUpEnabled string

@description('Auth__StepUp__MaxAge in seconds, 60 to 86400; the setting is left out while it is null (10 minutes).')
@minValue(60)
@maxValue(86400)
param stepUpMaxAgeSeconds int?

@description('Deletion__RetentionDays, 0 to 365; the setting is left out while it is null (14 days).')
@minValue(0)
@maxValue(365)
param deletionRetentionDays int?

@description('Deletion__MaxRequestUnitsPerSecond, 50 to 10000; the setting is left out while it is null (200).')
@minValue(50)
@maxValue(10000)
param deletionMaxRequestUnitsPerSecond int?

@description('The machine credential kinds turned off until mTLS exists.')
param disabledCredentialKinds string[]

@description('The secret levels this deployment doesn\'t offer; empty leaves KeyValues__DisabledProtections out.')
@allowed([
  'Hsm'
  'Byok'
  'Hyok'
])
param disabledSecretLevels string[]

@description('The plans of the organizations decide their features; false leaves the three Plans__ settings out.')
param plansEnabled bool

@description('From when on the plans decide, in UTC; checked by main.bicep.')
param plansIntroducedAt string

@description('How many days the existing machines of a kind go on working after the plan of their organization stopped including it.')
@minValue(0)
@maxValue(3650)
param plansGraceDays int

@description('AZURE_FUNCTIONS_ENVIRONMENT and DOTNET_ENVIRONMENT.')
param runtimeEnvironment string

@minValue(1)
@maxValue(1000)
param maximumInstanceCount int

@allowed([
  512
  2048
  4096
])
param instanceMemoryMB int

@description('Always-ready instances of the HTTP functions (the http group); 0 keeps none.')
@minValue(0)
param alwaysReadyInstances int

@description('true: authKitDomain is the custom AuthKit domain and issues the user tokens. false: the WorkOS API issues them.')
param authKitCustomDomain bool

@description('The user token exchange for the MCP server (Auth:TokenExchange); false keeps it off with no actor.')
param tokenExchangeEnabled bool

@description('The id of the MCP server\'s actor, Mcp:Actor:Id of the server.')
param mcpActorId string

@description('The MCP resource URL, e.g. https://mcp.2s.42for.net/mcp: the only aud of the person\'s tokens the actor may exchange.')
param mcpResourceUrl string

@description('The object id of the MCP server\'s managed identity: the sub of its actor tokens.')
param mcpIdentityPrincipalId string

@description('The App ID URI of "2S Platform Token Exchange", api://<app id>: the aud of the actor tokens.')
param mcpExchangeAudience string

@description('The clients the actor accepts (Actors__0__AllowedClientIds); empty: any client.')
param mcpAllowedClientIds string[]

@description('The clients that act with the actor\'s own policy only (Actors__0__TrustedClientIds).')
param mcpTrustedClientIds string[]

@description('The restrictions of every client outside mcpTrustedClientIds (Actors__0__UntrustedClientRestrictions): ReadOnly, or ReadOnlyWithoutConsent in its place, and NoSecretReveal. main.bicep refuses ReadOnlyWithoutConsent with authKitCustomDomain.')
@allowed([
  'ReadOnly'
  'ReadOnlyWithoutConsent'
  'NoSecretReveal'
])
param mcpUntrustedClientRestrictions string[]

@description('The clients the exchange refuses for every actor (Auth__TokenExchange__DeniedClientIds).')
param mcpDeniedClientIds string[]

// Without a custom domain, the user tokens the admin UI and sform get from the WorkOS API (user_management/authenticate)
// carry iss https://api.workos.com/user_management/<client id> (checked on a production token, 2026-11-11).
var authKitIssuer = authKitCustomDomain ? 'https://${authKitDomain}' : 'https://api.workos.com/user_management/${authKitClientId}'

var baseSettings = {
  AZURE_FUNCTIONS_ENVIRONMENT: runtimeEnvironment
  DOTNET_ENVIRONMENT: runtimeEnvironment
  AZURE_CLIENT_ID: identityClientId
  APPLICATIONINSIGHTS_CONNECTION_STRING: appInsightsConnectionString

  // Storage by identity; Backend.AzureStorage reads the same section (accountName, clientId).
  AzureWebJobsStorage__accountName: storageAccountName
  AzureWebJobsStorage__credential: 'managedidentity'
  AzureWebJobsStorage__clientId: identityClientId

  CosmosDb__Connection: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=${cosmosSecretName})'

  Auth__Provider: 'AuthKit'
  Auth__AuthKit__Issuer: authKitIssuer
  Auth__AuthKit__Audience: authKitAudience
  // Every signed-in user gets User.Impersonation and their roles decide the rest; without it every user gets 401.
  Auth__AuthKit__DefaultUserScopes__0: 'User.Impersonation'

  MachineAuth__DefaultCredentialKind: 'ApiKey'
  // The API never reads X-ARR-ClientCert, so nobody can fake a certificate with it.
  MachineAuth__IsCertificateHeaderFromClientAllowed: 'false'
  MachineAuth__TrustDomain: trustDomain
  MachineAuth__Authority__Kind: 'Cosmos'
  MachineAuth__Federation__PublicBaseUrl: 'https://${apiHostName}/api'

  // Both vault names of the API point at the one Premium vault, so the HSM level needs key names of its own: with the
  // prefix of the Standard level it would take that level's software key. Never remove it, also not for a rollback.
  AzureKeyVaults__default: keyVaultUri
  AzureKeyVaults__premium: keyVaultUri
  KeyValues__Protection__Hsm__KeyNamePrefix: 'hsm-'

  KeyValues__Protection__Emulator: 'false'
  KeyValues__Protection__Byok__ManagedIdentityClientId: identityClientId
}

var disabledKindSettings = toObject(
  range(0, length(disabledCredentialKinds)),
  i => 'MachineAuth__DisabledCredentialKinds__${i}',
  i => disabledCredentialKinds[i]
)

var disabledSecretLevelSettings = toObject(
  range(0, length(disabledSecretLevels)),
  i => 'KeyValues__DisabledProtections__${i}',
  i => disabledSecretLevels[i]
)

// The plans of the organizations (Plans): nothing while they are off, the API's default. The definitions and the plan of
// each organization are configurations of 42dotnet.main, view default, which Plans:Project and Plans:View name by default.
var planSettings = plansEnabled
  ? {
      Plans__Enabled: 'true'
      Plans__IntroducedAt: plansIntroducedAt
      Plans__GraceDays: string(plansGraceDays)
    }
  : {}

// The list wins over Auth__AuthKit__Audience in the API; the single value stays, so that a rollback to a build that reads
// only it still checks an audience.
var authKitAudienceSettings = toObject(
  range(0, length(authKitAudiences)),
  i => 'Auth__AuthKit__Audiences__${i}',
  i => authKitAudiences[i]
)

var authKitClientIdSetting = empty(authKitClientId) ? {} : { Auth__AuthKit__ClientId: authKitClientId }

var authKitDomainSetting = empty(authKitDomain) ? {} : { Auth__AuthKit__AuthKitDomain: 'https://${authKitDomain}' }

var authKitApiKeySetting = authKitApiKeyEnabled
  ? { Auth__AuthKit__ApiKey: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=authkit-api-key)' }
  : {}

// The user token exchange of the MCP server (docs/Platform/Storyteller/mcp.md, "Registering the actor in the API"). The
// server's sign-ins come from the AuthKit domain; while the API's issuer is another one (the WorkOS API, before the custom
// domain), the domain is an additional issuer, accepted for the exchange only. With the custom domain both are the same,
// and listing it would stop the API at start. The actor proves itself with a v1 token of its managed identity for the
// exchange application: issuer the tenant's v1 issuer, sub the identity's object id, aud the App ID URI; the API finds
// its keys through the issuer's discovery document (https://sts.windows.net/<tenant>/.well-known/openid-configuration).
// The defaults stay: Scopes User.Impersonation, NoSecretReveal (AllowSecrets off), 10-minute tokens, actor tokens up to
// 25 hours old (a managed identity token lives 24 hours and 5 minutes from its iat, and the platform caches it).
//
// The client policy (the client is the subject token's azp, appid or client_id): any MCP client may sign in, as dynamic
// registration needs, until AllowedClientIds lists the clients; a client of DeniedClientIds is refused for every actor;
// every client outside TrustedClientIds, and a sign-in that names no client, gets UntrustedClientRestrictions (ReadOnly
// and NoSecretReveal by default: it reads, changes nothing and reveals no secret; with ReadOnlyWithoutConsent in place of
// ReadOnly it changes only what a person allowed it in one project). Each list is written only while it has entries.
var authKitDomainIssuer = 'https://${authKitDomain}'
var tokenExchangeIssuerSettings = !tokenExchangeEnabled || empty(authKitDomain) || authKitDomainIssuer == authKitIssuer
  ? {}
  : {
      Auth__TokenExchange__AdditionalIssuers__0__Issuer: authKitDomainIssuer
      Auth__TokenExchange__AdditionalIssuers__0__JwksUri: '${authKitDomainIssuer}/oauth2/jwks'
    }

var tokenExchangeSettings = tokenExchangeEnabled
  ? {
      Auth__TokenExchange__Enabled: 'true'
      Auth__TokenExchange__Actors__0__Id: mcpActorId
      Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Issuer: 'https://sts.windows.net/${tenant().tenantId}/'
      Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Subject: mcpIdentityPrincipalId
      Auth__TokenExchange__Actors__0__Authentication__WorkloadIdentity__Audience: mcpExchangeAudience
      Auth__TokenExchange__Actors__0__SubjectAudiences__0: mcpResourceUrl
    }
  : {
      // No MCP server: the exchange answers unsupported_grant_type.
      Auth__TokenExchange__Enabled: 'false'
    }

var allowedClientSettings = tokenExchangeEnabled
  ? toObject(
      range(0, length(mcpAllowedClientIds)),
      i => 'Auth__TokenExchange__Actors__0__AllowedClientIds__${i}',
      i => mcpAllowedClientIds[i]
    )
  : {}

var trustedClientSettings = tokenExchangeEnabled
  ? toObject(
      range(0, length(mcpTrustedClientIds)),
      i => 'Auth__TokenExchange__Actors__0__TrustedClientIds__${i}',
      i => mcpTrustedClientIds[i]
    )
  : {}

var untrustedClientRestrictionSettings = tokenExchangeEnabled
  ? toObject(
      range(0, length(mcpUntrustedClientRestrictions)),
      i => 'Auth__TokenExchange__Actors__0__UntrustedClientRestrictions__${i}',
      i => mcpUntrustedClientRestrictions[i]
    )
  : {}

var deniedClientSettings = tokenExchangeEnabled
  ? toObject(
      range(0, length(mcpDeniedClientIds)),
      i => 'Auth__TokenExchange__DeniedClientIds__${i}',
      i => mcpDeniedClientIds[i]
    )
  : {}

var byokSetting = empty(byokClientId) ? {} : { KeyValues__Protection__Byok__ClientId: byokClientId }

var sentryDsnSetting = empty(sentryDsn) ? {} : { Sentry__Dsn: sentryDsn }

// All three or none: the API stops at its start with one or two of them. Or, with the own configuration, the organization
// and the owner alone: the pins, above the platform's source, so the platform names only the project (main.bicep refuses
// every other combination).
var exhibitionPinned = !empty(exhibitionOrganization) && !empty(exhibitionOwner)
var exhibitionPins = {
  Exhibition__Organization: exhibitionOrganization
  Exhibition__Owner: exhibitionOwner
}
var exhibitionSettings = !exhibitionPinned
  ? {}
  : !empty(exhibitionProject)
      ? union(exhibitionPins, { Exhibition__Project: exhibitionProject })
      : ownConfigurationEnabled ? exhibitionPins : {}

// The API's own configuration (docs/Platform/Storyteller/own-configuration.md): it reads exe.42.storyteller.system from
// itself, through its custom domain, as its Federated machine. The SDK asks the identity endpoint of the Function App for a
// token of the user-assigned identity for the audience, and exchanges it at the token endpoint of the machine's project.
// No setting is a secret.
var ownConfigurationSettings = !ownConfigurationEnabled
  ? {}
  : union(
      {
        OwnConfiguration__Enabled: 'true'
        STORYTELLER_ENDPOINT: 'https://${apiHostName}/api'
        STORYTELLER_KEY: ownConfigurationKey
        STORYTELLER_CLIENT_ID: ownConfigurationMachineId
        STORYTELLER_MANAGED_IDENTITY_RESOURCE: ownConfigurationAudience
        STORYTELLER_MANAGED_IDENTITY_CLIENT_ID: identityClientId
      },
      empty(ownConfigurationRefreshInterval) ? {} : { STORYTELLER_REFRESH_INTERVAL: ownConfigurationRefreshInterval }
    )

// The agreements (Legal): the two versions and the two URLs, all four or none, and the dates and the privacy policy with
// the four only, as the API stops at its start otherwise. main.bicep fails the deployment on a part of them, so leaving them out here only
// ever means a deployment that asks for no agreements.
var legalConfigured = !empty(legalCustomerLicenseVersion) && !empty(legalCustomerLicenseUrl) && !empty(legalDataProcessingVersion) && !empty(legalDataProcessingUrl)

var legalSettings = legalConfigured
  ? {
      Legal__CustomerLicenseVersion: legalCustomerLicenseVersion
      Legal__CustomerLicenseUrl: legalCustomerLicenseUrl
      Legal__DataProcessingVersion: legalDataProcessingVersion
      Legal__DataProcessingUrl: legalDataProcessingUrl
    }
  : {}

var legalCustomerLicenseEffectiveFromSetting = legalConfigured && !empty(legalCustomerLicenseEffectiveFrom)
  ? { Legal__CustomerLicenseEffectiveFrom: legalCustomerLicenseEffectiveFrom }
  : {}

var legalDataProcessingEffectiveFromSetting = legalConfigured && !empty(legalDataProcessingEffectiveFrom)
  ? { Legal__DataProcessingEffectiveFrom: legalDataProcessingEffectiveFrom }
  : {}

var legalPrivacyPolicyUrlSetting = legalConfigured && !empty(legalPrivacyPolicyUrl)
  ? { Legal__PrivacyPolicyUrl: legalPrivacyPolicyUrl }
  : {}

// The step-up of users (Auth:StepUp): only what is set, so the API's defaults apply otherwise.
var stepUpEnabledSetting = empty(stepUpEnabled) ? {} : { Auth__StepUp__Enabled: stepUpEnabled }

// Written as the TimeSpan the API reads: hh:mm:ss, and 1.00:00:00 for 24 hours (24:00:00 would be 24 days).
var stepUpMaxAge = stepUpMaxAgeSeconds ?? 0
var stepUpMaxAgeTimeSpan = stepUpMaxAge == 86400
  ? '1.00:00:00'
  : '${padLeft(string(stepUpMaxAge / 3600), 2, '0')}:${padLeft(string((stepUpMaxAge % 3600) / 60), 2, '0')}:${padLeft(string(stepUpMaxAge % 60), 2, '0')}'

var stepUpMaxAgeSetting = stepUpMaxAgeSeconds == null ? {} : { Auth__StepUp__MaxAge: stepUpMaxAgeTimeSpan }

// The deletion of organizations, projects and views (Deletion): only what is set, so the API's defaults apply otherwise
// (a restore window of 14 days, a purge of at most 200 RU/s). 0 days is a value, not an absence.
var deletionRetentionSetting = deletionRetentionDays == null ? {} : { Deletion__RetentionDays: string(deletionRetentionDays ?? 0) }
var deletionBudgetSetting = deletionMaxRequestUnitsPerSecond == null
  ? {}
  : { Deletion__MaxRequestUnitsPerSecond: string(deletionMaxRequestUnitsPerSecond ?? 0) }

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: planName
  location: location
  tags: tags
  kind: 'functionapp'
  sku: {
    tier: 'FlexConsumption'
    name: 'FC1'
  }
  properties: {
    reserved: true
  }
}

resource site 'Microsoft.Web/sites@2025-03-01' = {
  name: appName
  location: location
  tags: tags
  kind: 'functionapp,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    // mTLS comes in a later phase.
    clientCertEnabled: false
    keyVaultReferenceIdentity: identityId
    // Site-scoped certificates (the managed certificate of the API's domain) can only be turned on at creation. The
    // property is documented for Flex Consumption (functions-infrastructure-as-code, "Site-scoped certificates") but
    // missing from Bicep's type definitions of Microsoft.Web/sites.
    #disable-next-line BCP037
    siteScopedCertificatesEnabled: true
    siteConfig: {
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      ftpsState: 'Disabled'
      http20Enabled: true
      cors: {
        allowedOrigins: concat(
          [
            'https://${appHostName}'
          ],
          additionalCorsOrigins
        )
        supportCredentials: false
      }
    }
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storageBlobEndpoint}${deploymentContainerName}'
          authentication: {
            type: 'UserAssignedIdentity'
            userAssignedIdentityResourceId: identityId
          }
        }
      }
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: instanceMemoryMB
        alwaysReady: alwaysReadyInstances == 0
          ? []
          : [
              {
                name: 'http'
                instanceCount: alwaysReadyInstances
              }
            ]
      }
      runtime: {
        name: 'dotnet-isolated'
        version: '10.0'
      }
    }
  }
}

// The template owns the whole set of app settings: a setting added by hand is removed by the next run.
resource appSettings 'Microsoft.Web/sites/config@2025-03-01' = {
  parent: site
  name: 'appsettings'
  properties: union(baseSettings, disabledKindSettings, disabledSecretLevelSettings, planSettings, authKitAudienceSettings, authKitClientIdSetting, authKitDomainSetting, authKitApiKeySetting, tokenExchangeSettings, tokenExchangeIssuerSettings, allowedClientSettings, trustedClientSettings, untrustedClientRestrictionSettings, deniedClientSettings, byokSetting, sentryDsnSetting, exhibitionSettings, ownConfigurationSettings, legalSettings, legalCustomerLicenseEffectiveFromSetting, legalDataProcessingEffectiveFromSetting, legalPrivacyPolicyUrlSetting, stepUpEnabledSetting, stepUpMaxAgeSetting, deletionRetentionSetting, deletionBudgetSetting)
}

resource scmCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

resource ftpCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

output id string = site.id
output name string = site.name
output defaultHostName string = site.properties.defaultHostName
output customDomainVerificationId string = site.properties.customDomainVerificationId
