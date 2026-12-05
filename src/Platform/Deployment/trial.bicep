// The paid monitoring and security services tried during the credit period (424-245; runbook, "The credit period"):
// an availability test of the API, Microsoft Defender for Cloud, diagnostic logs of the vault, Cosmos DB and storage,
// and Azure Monitor alerts. Each is switched by a parameter, and enabled = false switches all of them off.
//
// Deployed only as the deployment stack prod-2s-trial, so that a run with a service switched off deletes what the
// service created; a plain deployment (az deployment sub create) would leave it in place:
//
//   az deployment sub what-if --location swedencentral --template-file trial.bicep --parameters parameters/prod.trial.bicepparam
//   az stack sub create --name prod-2s-trial --location swedencentral --template-file trial.bicep `
//     --parameters parameters/prod.trial.bicepparam --action-on-unmanage deleteResources --deny-settings-mode none --yes
//
// Two kinds of resources stay declared when off and are switched in place instead, because the stack can't delete them:
// the Defender plans (subscription settings; Free when off) and the diagnostic settings of the vault and the Cosmos DB
// account (their delete locks protect them too; every category disabled when off). The template changes none of the
// platform's resources and touches no lock.

targetScope = 'subscription'

import { environmentName, resourceNames, resourceTags } from 'naming.bicep'

@description('The category of the environment.')
param environment environmentName

@description('The region of the availability test (that of Application Insights).')
param location string = 'swedencentral'

@description('The region code in the name of the resource group.')
param regionCode string = 'eusec'

@description('The product part of the names.')
param product string = '2s'

@description('The company part of the globally unique names.')
param company string = '42fornet'

@description('The master switch: false switches every service off, whatever the switches below say.')
param enabled bool = false

@description('The standard availability test of the API on Application Insights.')
param availabilityTestEnabled bool = true

@description('The Defender for Cloud plans Key Vault, Storage, App Service and Cosmos DB of the subscription.')
param defenderEnabled bool = true

@description('The vault\'s AuditEvent logs to Log Analytics.')
param keyVaultAuditLogsEnabled bool = true

@description('Cosmos DB\'s DataPlaneRequests logs to Log Analytics.')
param cosmosRequestLogsEnabled bool = true

@description('The storage account\'s blob and queue logs to Log Analytics.')
param storageLogsEnabled bool = true

@description('The metric alert rules and their action group, which emails ownerEmail.')
param alertsEnabled bool = true

@description('The host name of the API, the target of the availability test.')
param apiHostName string

@description('The locations of the availability test (population tags of Application Insights), e.g. emea-nl-ams-azr for West Europe.')
@minLength(1)
@maxLength(16)
param availabilityTestLocations string[] = [
  'emea-nl-ams-azr' // West Europe
  'emea-gb-db3-azr' // North Europe
  'us-va-ash-azr' // East US
]

@description('The email address of the alerts; required only while the alerts are on.')
param ownerEmail string = ''

var names = resourceNames(environment, product, company, regionCode)
// The environment's tags, and one to group the trial's resources by in Cost Management.
var tags = union(resourceTags(environment), {
  trial: 'credit-period'
})

var defenderOn = enabled && defenderEnabled
var alertsOn = enabled && alertsEnabled

// Checked before anything is written: an action group without a receiver would send the alerts nowhere.
var ownerEmailChecked = alertsOn && empty(trim(ownerEmail))
  ? fail('ownerEmail is required while the alerts are on: set PLATFORM_OWNER_EMAIL.')
  : ownerEmail

// The plans of the issue. Storage: the current plan (DefenderForStorageV2) without malware scanning, which is charged
// from the first day, and without sensitive data discovery, which needs Defender CSPM.
var defenderPlans = [
  {
    name: 'KeyVaults'
    standard: {
      pricingTier: 'Standard'
    }
  }
  {
    name: 'StorageAccounts'
    standard: {
      pricingTier: 'Standard'
      subPlan: 'DefenderForStorageV2'
      extensions: [
        {
          name: 'OnUploadMalwareScanning'
          isEnabled: 'False'
        }
        {
          name: 'SensitiveDataDiscovery'
          isEnabled: 'False'
        }
      ]
    }
  }
  {
    name: 'AppServices'
    standard: {
      pricingTier: 'Standard'
    }
  }
  {
    name: 'CosmosDbs'
    standard: {
      pricingTier: 'Standard'
    }
  }
]

// Always declared: a plan is a setting of the subscription that ARM can't delete, so off is the Free tier. One at a
// time, as parallel writes of pricings can conflict.
@batchSize(1)
resource defender 'Microsoft.Security/pricings@2026-07-01' = [
  for plan in defenderPlans: {
    name: plan.name
    properties: defenderOn
      ? plan.standard
      : {
          pricingTier: 'Free'
        }
  }
]

module services 'modules/trial.bicep' = {
  name: 'platform-trial'
  scope: resourceGroup(names.resourceGroup)
  params: {
    namePrefix: '${environment}-${product}'
    location: location
    tags: tags
    logAnalyticsName: names.logAnalytics
    appInsightsName: names.appInsights
    functionAppName: names.functionApp
    keyVaultName: names.keyVault
    cosmosAccountName: names.cosmos
    storageAccountName: names.storage
    availabilityTest: enabled && availabilityTestEnabled
    keyVaultAuditLogs: enabled && keyVaultAuditLogsEnabled
    cosmosRequestLogs: enabled && cosmosRequestLogsEnabled
    storageLogs: enabled && storageLogsEnabled
    alerts: alertsOn
    apiHostName: apiHostName
    availabilityTestLocations: availabilityTestLocations
    ownerEmail: ownerEmailChecked
  }
}

@description('What is on after this run.')
output services object = {
  availabilityTest: enabled && availabilityTestEnabled
  defender: defenderOn
  keyVaultAuditLogs: enabled && keyVaultAuditLogsEnabled
  cosmosRequestLogs: enabled && cosmosRequestLogsEnabled
  storageLogs: enabled && storageLogsEnabled
  alerts: alertsOn
}
