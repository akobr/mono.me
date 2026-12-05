// The resource-group part of trial.bicep (424-245): the availability test, the diagnostic settings and the alerts of
// the credit period. A switched-off service is left out, so the deployment stack prod-2s-trial deletes its resources;
// the diagnostic settings of the vault and the Cosmos DB account stay declared with their category disabled instead,
// because the delete locks of both also protect their diagnostic settings.

@description('The first parts of the names, e.g. prod-2s.')
param namePrefix string
param location string
param tags object

param logAnalyticsName string
param appInsightsName string
param keyVaultName string
param cosmosAccountName string
param storageAccountName string

param availabilityTest bool
param keyVaultAuditLogs bool
param cosmosRequestLogs bool
param storageLogs bool
param alerts bool

@description('The host name of the API.')
param apiHostName string

@description('The population tags of the test locations.')
param availabilityTestLocations string[]

@description('The receiver of the alerts; empty only while the alerts are off.')
param ownerEmail string

// The name of every diagnostic setting of the trial; a setting kept later gets another name in main.bicep.
var diagnosticSettingName = 'trial-log-analytics'

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-02-01' existing = {
  name: logAnalyticsName
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
}

resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2025-04-15' existing = {
  name: cosmosAccountName
}

resource storage 'Microsoft.Storage/storageAccounts@2025-01-01' existing = {
  name: storageAccountName

  resource blobService 'blobServices' existing = {
    name: 'default'
  }

  resource queueService 'queueServices' existing = {
    name: 'default'
  }
}

// 1. The availability test: the anonymous discovery endpoint of the API, every 5 minutes from each location, a
// failure only after three failed tries. The certificate check fails a week before the managed certificate runs out.
var webTestName = '${namePrefix}-api-availability'

resource webTest 'Microsoft.Insights/webtests@2022-06-15' = if (availabilityTest) {
  name: webTestName
  location: location
  // The hidden link ties the test to its Application Insights resource (Availability in the portal).
  tags: union(tags, {
    'hidden-link:${appInsights.id}': 'Resource'
  })
  kind: 'standard'
  properties: {
    SyntheticMonitorId: webTestName
    Name: 'API: GET /api/v1/auth/configuration'
    Description: 'The API answers its anonymous discovery endpoint with 200 (424-245, the credit period).'
    Enabled: true
    Kind: 'standard'
    Frequency: 300
    Timeout: 30
    RetryEnabled: true
    Locations: [
      for id in availabilityTestLocations: {
        Id: id
      }
    ]
    Request: {
      RequestUrl: 'https://${apiHostName}/api/v1/auth/configuration'
      HttpVerb: 'GET'
      FollowRedirects: false
      ParseDependentRequests: false
    }
    ValidationRules: {
      ExpectedHttpStatusCode: 200
      IgnoreHttpStatusCode: false
      SSLCheck: true
      SSLCertRemainingLifetimeCheck: 7
    }
  }
}

// 3. The diagnostic logs, into prod-2s-log; no metrics (Azure Monitor keeps the platform metrics anyway, for free).
// The newest version of diagnostic settings, and the first with logAnalyticsDestinationType; there is no newer GA one.

// The vault's audit trail (AzureDiagnostics): who read or used which secret or key, and when. Always declared: the
// vault's delete lock blocks deleting the setting, so off disables its category.
#disable-next-line use-recent-api-versions
resource vaultLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: diagnosticSettingName
  scope: vault
  properties: {
    workspaceId: workspace.id
    logs: [
      {
        category: 'AuditEvent'
        enabled: keyVaultAuditLogs
      }
    ]
  }
}

// Every data plane request with its request charge (CDBDataPlaneRequests). Always declared, as the vault's.
#disable-next-line use-recent-api-versions
resource cosmosLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: diagnosticSettingName
  scope: cosmos
  properties: {
    workspaceId: workspace.id
    logAnalyticsDestinationType: 'Dedicated'
    logs: [
      {
        category: 'DataPlaneRequests'
        enabled: cosmosRequestLogs
      }
    ]
  }
}

var storageLogCategories = [
  'StorageRead'
  'StorageWrite'
  'StorageDelete'
]

// StorageBlobLogs and StorageQueueLogs. The account has no lock, so off leaves them out and the stack deletes them.
#disable-next-line use-recent-api-versions
resource blobLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (storageLogs) {
  name: diagnosticSettingName
  scope: storage::blobService
  properties: {
    workspaceId: workspace.id
    logs: [
      for category in storageLogCategories: {
        category: category
        enabled: true
      }
    ]
  }
}

#disable-next-line use-recent-api-versions
resource queueLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (storageLogs) {
  name: diagnosticSettingName
  scope: storage::queueService
  properties: {
    workspaceId: workspace.id
    logs: [
      for category in storageLogCategories: {
        category: category
        enabled: true
      }
    ]
  }
}

// 4. The alerts: one action group that emails the owner, and metric alert rules. Most fire on the first occurrence on
// purpose, to learn during the trial which ones are noise. Together they watch about 10 time series (one per
// dimension value), the first 10 free, then 0.10 USD each a month.
resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = if (alerts) {
  name: '${namePrefix}-owner-ag'
  location: 'Global'
  tags: tags
  properties: {
    groupShortName: '2s-owner'
    enabled: true
    emailReceivers: [
      {
        name: 'owner'
        emailAddress: ownerEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

var metricRules = [
  {
    // From Application Insights, not the site's Http5xx: Microsoft doesn't list Http5xx among the metrics of a Flex
    // Consumption app, and a rule on a metric the app doesn't have would fail the whole run. A 5xx of the platform's
    // front end, before the worker, isn't seen here; the availability test is the check of that.
    name: '${namePrefix}-api-5xx-alert'
    description: 'The API answered with 500, 502, 503 or 504 (Application Insights requests).'
    severity: 2
    scope: appInsights.id
    metricNamespace: 'microsoft.insights/components'
    metricName: 'requests/count'
    timeAggregation: 'Count'
    threshold: 0
    dimensions: [
      {
        name: 'request/resultCode'
        operator: 'Include'
        values: [
          '500'
          '502'
          '503'
          '504'
        ]
      }
    ]
  }
  {
    // Application Insights marks a request as failed when it ends with 400 or more (except 401) or throws: failed
    // executions, but also clients' mistakes, hence the margin.
    name: '${namePrefix}-api-failures-alert'
    description: 'More than 5 failed requests (executions) of the API in 15 minutes (Application Insights).'
    severity: 3
    scope: appInsights.id
    metricNamespace: 'microsoft.insights/components'
    metricName: 'requests/failed'
    timeAggregation: 'Count'
    threshold: 5
    dimensions: []
  }
  {
    name: '${namePrefix}-cdb-throttling-alert'
    description: 'Cosmos DB throttled requests with 429: the free tier\'s 1000 RU/s were not enough.'
    severity: 2
    scope: cosmos.id
    metricNamespace: 'Microsoft.DocumentDB/databaseAccounts'
    metricName: 'TotalRequests'
    timeAggregation: 'Count'
    threshold: 0
    dimensions: [
      {
        name: 'StatusCode'
        operator: 'Include'
        values: [
          '429'
        ]
      }
    ]
  }
  {
    name: '${namePrefix}-kv-throttling-alert'
    description: 'The vault throttled requests with 429.'
    severity: 2
    scope: vault.id
    metricNamespace: 'Microsoft.KeyVault/vaults'
    metricName: 'ServiceApiResult'
    timeAggregation: 'Count'
    threshold: 0
    dimensions: [
      {
        name: 'StatusCode'
        operator: 'Include'
        values: [
          '429'
        ]
      }
    ]
  }
  {
    name: '${namePrefix}-kv-errors-alert'
    description: 'The vault answered with 5xx.'
    severity: 2
    scope: vault.id
    metricNamespace: 'Microsoft.KeyVault/vaults'
    metricName: 'ServiceApiResult'
    timeAggregation: 'Count'
    threshold: 0
    dimensions: [
      {
        name: 'StatusCodeClass'
        operator: 'Include'
        values: [
          '5xx'
        ]
      }
    ]
  }
  {
    // 401 is left out: every client's first request is answered with 401, the challenge of the vault's sign-in.
    name: '${namePrefix}-kv-denied-alert'
    description: 'The vault refused a request with 403: a caller without a role, or a role missing.'
    severity: 2
    scope: vault.id
    metricNamespace: 'Microsoft.KeyVault/vaults'
    metricName: 'ServiceApiResult'
    timeAggregation: 'Count'
    threshold: 0
    dimensions: [
      {
        name: 'StatusCode'
        operator: 'Include'
        values: [
          '403'
        ]
      }
    ]
  }
]

resource metricAlerts 'Microsoft.Insights/metricAlerts@2026-01-01' = [
  for rule in metricRules: if (alerts) {
    name: rule.name
    location: 'global'
    tags: tags
    properties: {
      description: rule.description
      severity: rule.severity
      enabled: true
      scopes: [
        rule.scope
      ]
      evaluationFrequency: 'PT5M'
      windowSize: 'PT15M'
      autoMitigate: true
      criteria: {
        'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
        allOf: [
          {
            criterionType: 'StaticThresholdCriterion'
            name: 'threshold'
            metricNamespace: rule.metricNamespace
            metricName: rule.metricName
            timeAggregation: rule.timeAggregation
            operator: 'GreaterThan'
            threshold: rule.threshold
            dimensions: rule.dimensions
          }
        ]
      }
      actions: [
        {
          actionGroupId: actionGroup.id
        }
      ]
    }
  }
]

// Only while the test exists: 2 of the locations failing (each after its three tries) for 5 minutes.
resource availabilityAlert 'Microsoft.Insights/metricAlerts@2026-01-01' = if (alerts && availabilityTest) {
  name: '${namePrefix}-api-availability-alert'
  location: 'global'
  tags: union(tags, {
    'hidden-link:${appInsights.id}': 'Resource'
    'hidden-link:${webTest.id}': 'Resource'
  })
  properties: {
    description: 'The availability test of the API failed from 2 or more locations.'
    severity: 1
    enabled: true
    scopes: [
      webTest.id
      appInsights.id
    ]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    autoMitigate: true
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.WebtestLocationAvailabilityCriteria'
      webTestId: webTest.id
      componentId: appInsights.id
      failedLocationCount: min(2, length(availabilityTestLocations))
    }
    actions: [
      {
        actionGroupId: actionGroup.id
      }
    ]
  }
}
