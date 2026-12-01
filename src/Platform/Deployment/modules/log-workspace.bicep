// A Log Analytics workspace with a daily cap and nothing else: the exhibition playground's own (exhibition.bicep), for
// the console and system logs of its Container Apps environment. The platform's workspace comes with Application
// Insights from monitoring.bicep. The free 5 GB a month is per billing account, so a second workspace shares it with the
// first: the cap here is what the second one may take of it.

param name string
param location string
param tags object

@description('The daily cap of the workspace in GB, as a string because Bicep has no decimal literals.')
param dailyCapGb string

@minValue(30)
param retentionInDays int = 30

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-02-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: retentionInDays
    workspaceCapping: {
      dailyQuotaGb: json(dailyCapGb)
    }
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

output id string = workspace.id
output name string = workspace.name
