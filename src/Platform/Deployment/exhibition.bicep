// The exhibition playground (docs/Platform/Deployment/runbook-exhibition.md): the front door of the exhibition and the
// applications of Fourth Wall Software that run on it. A resource group of its own, deployed and removed as one unit:
// a Static Web App for the SPA, and a Container Apps environment with five services scaled to zero between visits: the
// Director, which plays the scenarios, and the applications cad, crm, hr and social.
//
//   az deployment sub what-if --name prod-2sx-main --location swedencentral --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam
//   az deployment sub create  --name prod-2sx-main --location swedencentral --template-file exhibition.bicep --parameters parameters/prod.exhibition.bicepparam
//
// It never runs main.bicep and touches nothing of the platform's group. What the platform gives it is one CORS origin
// (additionalCorsOrigins of main.bicep) and five machines of the exhibition's project, made by hand (runbook, step 6).
//
// No secret anywhere. A service signs in to the 2S API as a machine federated with its own managed identity, which has
// no Azure role. The three variables of that credential are written together, and only once the machine exists: a
// half-set credential stops a service at its start, and the first run has no machine yet. Until then a service starts
// without the platform.
//
// The images belong to the workflow Platform.Exhibition.yml: the first run takes the initial images, and with
// appsExist every later run keeps what the workflow deployed (modules/mcp-existing.bicep).

targetScope = 'subscription'

import { environmentName, exhibitionResourceNames, exhibitionResourceTags } from 'naming.bicep'

@description('The category of the environment.')
param environment environmentName

@description('The region of every resource but the Static Web App: the platform\'s (decision 5).')
param location string = 'swedencentral'

@description('The region code in the name of the resource group (eusec: Europe, Sweden Central).')
param regionCode string = 'eusec'

@description('The product part of the names: 2sx, the 2S exhibition.')
param product string = '2sx'

@description('The location of the Static Web App\'s metadata only (Static Web Apps have no Sweden Central location, and West Europe refuses new tenants).')
param staticWebAppLocation string = 'eastus2'

@description('The DNS zone of the host names, for the DNS record of the outputs.')
param dnsZone string

@description('The host name of the SPA, e.g. exhibition.2s.42for.net: the first CORS origin of the five services.')
param exhibitionHostName string

@description('The host name of the API: the services read and write https://<host>/api.')
param apiHostName string

@description('The host name of the admin UI, which the SPA links to.')
param appHostName string

@description('The AuthKit domain of WorkOS production, as in main.bicep: the custom domain (auth.42for.net) or, until it exists, the environment\'s <subdomain>.authkit.app.')
param authKitDomain string

@description('true when authKitDomain is the custom AuthKit domain, as in main.bicep: it then issues the visitors\' tokens and is the SPA\'s AuthKit host. false: the WorkOS API issues them, and the SPA keeps its session in localStorage.')
param authKitCustomDomain bool = true

@description('The WorkOS production client id (client_…), as in main.bicep: the Director reads the keys of the visitors\' tokens by it.')
param authKitClientId string

@description('The aud of the WorkOS JWT template, as in main.bicep: the audience of a visitor\'s token while authKitAudiences lists none.')
param authKitAudience string

@description('The audiences of the 2S WorkOS applications, as in main.bicep: with entries, a visitor\'s token must carry one of them, and authKitAudience no longer counts.')
param authKitAudiences string[] = []

@description('The organization of the exhibition\'s project.')
param stageOrganization string = 'fourth-wall'

@description('The exhibition\'s project.')
param stageProject string = 'toons-and-tyrants'

@description('The view that the applications read and the Director writes: the stage. Never default, which stays what its seed holds.')
param stageView string = 'stage'

@description('The daily cap of the playground\'s Log Analytics workspace in GB. Small, because the free 5 GB a month is shared with the platform\'s workspace.')
param logDailyCapGb string = '0.05'

@description('The monthly budget of the playground\'s resource group in the billing currency; alerts at 50 and 100 % of the actual cost and at 100 % of the forecast.')
@minValue(1)
param exhibitionBudgetAmount int = 10

@description('The first day of the budget\'s first month (yyyy-MM-01): the month of the run that creates it, or a later one. Fixed once the budget exists.')
param exhibitionBudgetStartDate string

@description('The email address of the budget\'s alerts.')
@minLength(3)
param ownerEmail string

@description('The object id of the service principal of "2S Exhibition Deployment" (scripts/New-DeploymentApplication.ps1 with its own display name and environment): Container Apps Contributor on the five apps and nothing else. Empty gives no role.')
param exhibitionDeploymentPrincipalId string = ''

@description('The application id of "2S Platform Machine Federation" (scripts/New-MachineFederationApplication.ps1): the services ask their managed identities for tokens for api://<this id>. Empty leaves the credential of every service out.')
param storytellerAudienceAppId string = ''

@description('The id of the Director\'s machine in the exhibition\'s project: the writer. Empty until it exists; the Director then starts without the platform and plays no scenario.')
param directorMachineId string = ''

@description('The id of the machine of the application cad, a reader restricted to rst.cad. Empty until it exists.')
param cadMachineId string = ''

@description('The id of the machine of the application crm, a reader restricted to rst.crm. Empty until it exists.')
param crmMachineId string = ''

@description('The id of the machine of the application hr, a reader restricted to rst.hr. Empty until it exists.')
param hrMachineId string = ''

@description('The id of the machine of the application social, a reader restricted to rst.social. Empty until it exists.')
param socialMachineId string = ''

@description('The fewest replicas of the Director: 0 (the default) scales it to zero between visits, with a cold start of 10 to 30 seconds and a restore of the whole catalog at each start; 1 keeps it up, billed all the time. Never more than one replica: the stage is a lock in its memory.')
@minValue(0)
@maxValue(1)
param directorMinReplicas int = 0

@description('true once the five Container Apps exist: the template then keeps the images that Platform.Exhibition.yml deployed. false only for the run that creates them.')
param appsExist bool = false

@description('The image of the run that creates the Director, e.g. ghcr.io/akobr/2s-exhibition-director:<commit>. Ignored once appsExist.')
param directorInitialImage string = ''

@description('The image of the run that creates the application cad, e.g. ghcr.io/akobr/2s-exhibition-cad:<commit>. Ignored once appsExist.')
param cadInitialImage string = ''

@description('The image of the run that creates the application crm. Ignored once appsExist.')
param crmInitialImage string = ''

@description('The image of the run that creates the application hr. Ignored once appsExist.')
param hrInitialImage string = ''

@description('The image of the run that creates the application social. Ignored once appsExist.')
param socialInitialImage string = ''

@description('Binds exhibitionHostName to the Static Web App; true only once its CNAME (the output dnsRecords) resolves. false (the default) binds nothing, and leaves a bound domain as it is.')
param bindCustomDomain bool = false

@description('Further environment variables of the four applications, name to value: the levers of the runbook, such as the read intervals Exhibition__Refresh__*. The template\'s own settings win over an entry of the same name.')
param additionalApplicationSettings object = {}

var names = exhibitionResourceNames(environment, product, regionCode)
var tags = exhibitionResourceTags(environment)

// One replica at most: the Director's stage is a lock in its memory, and an application keeps the state of its visitors
// in memory. The last replica goes 300 seconds after the last request, the platform's own default.
var maxReplicas = 1
var cooldownSeconds = 300

// Checked before anything is written: each of these would give a service a setting that stops it at its start, or one
// that never works.
var budgetStartDateChecked = length(exhibitionBudgetStartDate) != 10 || !endsWith(exhibitionBudgetStartDate, '-01')
  ? fail('exhibitionBudgetStartDate must be the first day of the month of the run that creates the budget (yyyy-MM-01), or of a later month.')
  : exhibitionBudgetStartDate
var audienceAppIdChecked = !empty(storytellerAudienceAppId) && (length(storytellerAudienceAppId) != 36 || length(split(storytellerAudienceAppId, '-')) != 5)
  ? fail('storytellerAudienceAppId must be the application id (a GUID) of "2S Platform Machine Federation": New-MachineFederationApplication.ps1 prints it.')
  : storytellerAudienceAppId
var authKitClientIdChecked = empty(authKitClientId)
  ? fail('authKitClientId is required: the Director reads the keys of the visitors\' tokens by it, and refuses to start without them.')
  : authKitClientId
var stageViewChecked = empty(stageView) || toLower(stageView) == 'default'
  ? fail('stageView must not be default: the Director refuses to write the view that holds what the seed holds.')
  : stageView

// The images of the run that creates the apps, checked together so that one message names every missing one; a later
// run never asks for them.
var initialImages = {
  director: directorInitialImage
  cad: cadInitialImage
  crm: crmInitialImage
  hr: hrInitialImage
  social: socialInitialImage
}
var missingInitialImages = map(filter(items(initialImages), image => empty(image.value)), image => '${image.key}InitialImage')
var initialImagesChecked = !appsExist && !empty(missingInitialImages)
  ? fail('The run that creates the Container Apps (appsExist = false) needs every initial image; missing: ${join(missingInitialImages, ', ')}.')
  : initialImages

// The issuer and the audiences of a visitor's token, as modules/functions.bicep gives them to the API: with the custom
// AuthKit domain the domain issues the tokens, without it the WorkOS API does, per client id. The Director takes a list
// of audiences only, so the single audience is the list while authKitAudiences is empty.
var visitorIssuer = authKitCustomDomain
  ? empty(authKitDomain) ? fail('authKitDomain is required with authKitCustomDomain: it issues the visitors\' tokens.') : 'https://${authKitDomain}'
  : 'https://api.workos.com/user_management/${authKitClientIdChecked}'
var visitorAudiences = !empty(authKitAudiences)
  ? authKitAudiences
  : empty(authKitAudience) ? fail('authKitAudience or authKitAudiences is required: the Director refuses to start without an audience.') : [authKitAudience]
var visitorAudienceSettings = toObject(
  range(0, length(visitorAudiences)),
  i => 'Director__Visitors__Audiences__${i}',
  i => visitorAudiences[i]
)

// A machine federated with the service's managed identity (docs/Platform/Storyteller/authentication.md, "Azure managed
// identity"): the machine id, the audience the identity asks a token for, and the identity. All three or none.
func machineSettings(machineId string, audienceAppId string, identityClientId string) object =>
  empty(machineId) || empty(audienceAppId)
    ? {}
    : {
        STORYTELLER_CLIENT_ID: machineId
        STORYTELLER_MANAGED_IDENTITY_RESOURCE: 'api://${audienceAppId}'
        STORYTELLER_MANAGED_IDENTITY_CLIENT_ID: identityClientId
      }

func relativeName(hostName string, zone string) string =>
  endsWith(hostName, '.${zone}') ? substring(hostName, 0, length(hostName) - length(zone) - 1) : hostName

resource group 'Microsoft.Resources/resourceGroups@2025-04-01' = {
  name: names.resourceGroup
  location: location
  tags: tags
}

// Every cost of the group. The platform's two budgets count the subscription, so they count these apps too.
module budget 'modules/budget.bicep' = {
  name: 'exhibition-budget'
  scope: group
  params: {
    name: names.budget
    amount: exhibitionBudgetAmount
    startDate: budgetStartDateChecked
    contactEmail: ownerEmail
  }
}

module logWorkspace 'modules/log-workspace.bicep' = {
  name: 'exhibition-log-workspace'
  scope: group
  params: {
    name: names.logAnalytics
    location: location
    tags: tags
    dailyCapGb: logDailyCapGb
  }
}

module containerEnvironment 'modules/container-environment.bicep' = {
  name: 'exhibition-container-environment'
  scope: group
  params: {
    name: names.containerAppsEnvironment
    location: location
    tags: tags
    logAnalyticsWorkspaceId: logWorkspace.outputs.id
  }
}

// The SPA on the Free plan. Its deployment token is the one secret of the GitHub environment.
module staticWebApp 'modules/staticwebapp.bicep' = {
  name: 'exhibition-staticwebapp'
  scope: group
  params: {
    name: names.staticWebApp
    location: staticWebAppLocation
    tags: tags
  }
}

module staticWebAppDomain 'modules/staticwebapp-domain.bicep' = if (bindCustomDomain) {
  name: 'exhibition-staticwebapp-domain'
  scope: group
  params: {
    staticWebAppName: staticWebApp.outputs.name
    hostName: exhibitionHostName
  }
}

// One identity per service, with no Azure role: its object id is the subject of the service's machine, so an identity
// that is re-created needs a new rule of its machine (runbook, step 6).
module directorIdentity 'modules/identity.bicep' = {
  name: 'exhibition-director-identity'
  scope: group
  params: {
    name: names.identities.director
    location: location
    tags: tags
  }
}

module cadIdentity 'modules/identity.bicep' = {
  name: 'exhibition-cad-identity'
  scope: group
  params: {
    name: names.identities.cad
    location: location
    tags: tags
  }
}

module crmIdentity 'modules/identity.bicep' = {
  name: 'exhibition-crm-identity'
  scope: group
  params: {
    name: names.identities.crm
    location: location
    tags: tags
  }
}

module hrIdentity 'modules/identity.bicep' = {
  name: 'exhibition-hr-identity'
  scope: group
  params: {
    name: names.identities.hr
    location: location
    tags: tags
  }
}

module socialIdentity 'modules/identity.bicep' = {
  name: 'exhibition-social-identity'
  scope: group
  params: {
    name: names.identities.social
    location: location
    tags: tags
  }
}

// The apps as they run, read before they are written again: the images that the workflow deployed.
module directorExisting 'modules/mcp-existing.bicep' = {
  name: 'exhibition-director-existing'
  scope: group
  params: {
    appName: names.apps.director
    exists: appsExist
  }
}

module cadExisting 'modules/mcp-existing.bicep' = {
  name: 'exhibition-cad-existing'
  scope: group
  params: {
    appName: names.apps.cad
    exists: appsExist
  }
}

module crmExisting 'modules/mcp-existing.bicep' = {
  name: 'exhibition-crm-existing'
  scope: group
  params: {
    appName: names.apps.crm
    exists: appsExist
  }
}

module hrExisting 'modules/mcp-existing.bicep' = {
  name: 'exhibition-hr-existing'
  scope: group
  params: {
    appName: names.apps.hr
    exists: appsExist
  }
}

module socialExisting 'modules/mcp-existing.bicep' = {
  name: 'exhibition-social-existing'
  scope: group
  params: {
    appName: names.apps.social
    exists: appsExist
  }
}

// What every service gets. Two CORS origins: the SPA's host name, and the Static Web App's default host name, so that
// the applications and the scenarios also answer the SPA before its custom domain is bound (the sign-in and the join
// still need the custom domain: WorkOS and the API know only that origin).
var serviceSettings = {
  STORYTELLER_ENDPOINT: 'https://${apiHostName}/api'
  Exhibition__Cors__AllowedOrigins__0: 'https://${exhibitionHostName}'
  Exhibition__Cors__AllowedOrigins__1: 'https://${staticWebApp.outputs.defaultHostName}'
}

// The Director: the stage it writes, and how it validates a visitor's token. Its keys come from
// https://api.workos.com/sso/jwks/<client id>, which the Director builds from the client id.
var directorSettings = union(
  serviceSettings,
  {
    Director__Stage__Organization: stageOrganization
    Director__Stage__Project: stageProject
    Director__Stage__View: stageViewChecked
    Director__Visitors__Issuer: visitorIssuer
    Director__Visitors__ClientId: authKitClientIdChecked
  },
  visitorAudienceSettings,
  machineSettings(directorMachineId, audienceAppIdChecked, directorIdentity.outputs.clientId)
)

module director 'modules/container-app.bicep' = {
  name: 'exhibition-director'
  scope: group
  params: {
    name: names.apps.director
    containerName: 'director'
    location: location
    tags: tags
    environmentId: containerEnvironment.outputs.id
    identityId: directorIdentity.outputs.id
    image: appsExist ? directorExisting.outputs.image : initialImagesChecked.director
    settings: directorSettings
    minReplicas: directorMinReplicas
    maxReplicas: maxReplicas
    cooldownSeconds: cooldownSeconds
    deploymentPrincipalId: exhibitionDeploymentPrincipalId
  }
}

// The four applications: each serves the AppUsages of one Solution, which its key names, and asks the Director whether a
// run is on stage. The template's own settings win over the additional ones.
var applicationSettings = union(
  additionalApplicationSettings,
  serviceSettings,
  {
    Exhibition__Director__Url: 'https://${director.outputs.fqdn}'
  }
)
var stageKeyPrefix = '@${stageOrganization}.${stageProject}.${stageViewChecked}.rst.'

module cad 'modules/container-app.bicep' = {
  name: 'exhibition-cad'
  scope: group
  params: {
    name: names.apps.cad
    containerName: 'cad'
    location: location
    tags: tags
    environmentId: containerEnvironment.outputs.id
    identityId: cadIdentity.outputs.id
    image: appsExist ? cadExisting.outputs.image : initialImagesChecked.cad
    settings: union(
      applicationSettings,
      { STORYTELLER_KEY: '${stageKeyPrefix}cad' },
      machineSettings(cadMachineId, audienceAppIdChecked, cadIdentity.outputs.clientId)
    )
    minReplicas: 0
    maxReplicas: maxReplicas
    cooldownSeconds: cooldownSeconds
    deploymentPrincipalId: exhibitionDeploymentPrincipalId
  }
}

module crm 'modules/container-app.bicep' = {
  name: 'exhibition-crm'
  scope: group
  params: {
    name: names.apps.crm
    containerName: 'crm'
    location: location
    tags: tags
    environmentId: containerEnvironment.outputs.id
    identityId: crmIdentity.outputs.id
    image: appsExist ? crmExisting.outputs.image : initialImagesChecked.crm
    settings: union(
      applicationSettings,
      { STORYTELLER_KEY: '${stageKeyPrefix}crm' },
      machineSettings(crmMachineId, audienceAppIdChecked, crmIdentity.outputs.clientId)
    )
    minReplicas: 0
    maxReplicas: maxReplicas
    cooldownSeconds: cooldownSeconds
    deploymentPrincipalId: exhibitionDeploymentPrincipalId
  }
}

module hr 'modules/container-app.bicep' = {
  name: 'exhibition-hr'
  scope: group
  params: {
    name: names.apps.hr
    containerName: 'hr'
    location: location
    tags: tags
    environmentId: containerEnvironment.outputs.id
    identityId: hrIdentity.outputs.id
    image: appsExist ? hrExisting.outputs.image : initialImagesChecked.hr
    settings: union(
      applicationSettings,
      { STORYTELLER_KEY: '${stageKeyPrefix}hr' },
      machineSettings(hrMachineId, audienceAppIdChecked, hrIdentity.outputs.clientId)
    )
    minReplicas: 0
    maxReplicas: maxReplicas
    cooldownSeconds: cooldownSeconds
    deploymentPrincipalId: exhibitionDeploymentPrincipalId
  }
}

module social 'modules/container-app.bicep' = {
  name: 'exhibition-social'
  scope: group
  params: {
    name: names.apps.social
    containerName: 'social'
    location: location
    tags: tags
    environmentId: containerEnvironment.outputs.id
    identityId: socialIdentity.outputs.id
    image: appsExist ? socialExisting.outputs.image : initialImagesChecked.social
    settings: union(
      applicationSettings,
      { STORYTELLER_KEY: '${stageKeyPrefix}social' },
      machineSettings(socialMachineId, audienceAppIdChecked, socialIdentity.outputs.clientId)
    )
    minReplicas: 0
    maxReplicas: maxReplicas
    cooldownSeconds: cooldownSeconds
    deploymentPrincipalId: exhibitionDeploymentPrincipalId
  }
}

output tenantId string = tenant().tenantId
output subscriptionId string = subscription().subscriptionId
output resourceGroupName string = group.name
output names object = names

output staticWebAppName string = staticWebApp.outputs.name
output staticWebAppDefaultHostName string = staticWebApp.outputs.defaultHostName
output exhibitionUrl string = 'https://${exhibitionHostName}'

@description('The five services, by name: the Container App, its default host name and URL, and its identity. identityPrincipalId is the subject of the service\'s machine (runbook, step 6).')
output services object = {
  director: {
    appName: director.outputs.name
    hostName: director.outputs.fqdn
    url: 'https://${director.outputs.fqdn}'
    identityPrincipalId: directorIdentity.outputs.principalId
    identityClientId: directorIdentity.outputs.clientId
  }
  cad: {
    appName: cad.outputs.name
    hostName: cad.outputs.fqdn
    url: 'https://${cad.outputs.fqdn}'
    identityPrincipalId: cadIdentity.outputs.principalId
    identityClientId: cadIdentity.outputs.clientId
  }
  crm: {
    appName: crm.outputs.name
    hostName: crm.outputs.fqdn
    url: 'https://${crm.outputs.fqdn}'
    identityPrincipalId: crmIdentity.outputs.principalId
    identityClientId: crmIdentity.outputs.clientId
  }
  hr: {
    appName: hr.outputs.name
    hostName: hr.outputs.fqdn
    url: 'https://${hr.outputs.fqdn}'
    identityPrincipalId: hrIdentity.outputs.principalId
    identityClientId: hrIdentity.outputs.clientId
  }
  social: {
    appName: social.outputs.name
    hostName: social.outputs.fqdn
    url: 'https://${social.outputs.fqdn}'
    identityPrincipalId: socialIdentity.outputs.principalId
    identityClientId: socialIdentity.outputs.clientId
  }
}

// For the SPA's app-config.json (scripts/Set-ExhibitionGitHubEnvironment.ps1), as main.bicep gives the admin UI's.
output apiBaseUrl string = 'https://${apiHostName}/api'
output adminUrl string = 'https://${appHostName}'
// The SPA's AuthKit host (AUTH_API_HOSTNAME): the custom domain, or empty without one.
output authApiHostname string = authKitCustomDomain ? authKitDomain : ''
// AUTH_LOCAL_STORAGE_SESSION of the SPA: true only without a custom AuthKit domain.
output authLocalStorageSession bool = !authKitCustomDomain

// The audience of the machines' rules, and the issuer of their trusted issuer (v1 tokens of the tenant).
output machineAudience string = empty(audienceAppIdChecked) ? '' : 'api://${audienceAppIdChecked}'
output machineIssuer string = 'https://sts.windows.net/${tenant().tenantId}/'

@description('The record of the SPA in the zone dnsZone. Create it, wait until it resolves, then set bindCustomDomain. The backends keep their default host names.')
output dnsRecords object[] = [
  {
    name: relativeName(exhibitionHostName, dnsZone)
    type: 'CNAME'
    value: staticWebApp.outputs.defaultHostName
  }
]
