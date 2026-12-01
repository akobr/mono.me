// A Container Apps environment on the Consumption profile only, with its console and system logs in a Log Analytics
// workspace: what mcp.bicep creates for the MCP server, as a module of its own for a second environment (the exhibition
// playground's, exhibition.bicep). No base fee, no virtual network and no zone redundancy. The monthly free grant of
// Container Apps is per subscription, so the apps of every environment share it.

param name string
param location string
param tags object

@description('The resource id of the Log Analytics workspace that gets the logs.')
param logAnalyticsWorkspaceId string

resource environment 'Microsoft.App/managedEnvironments@2026-07-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    // Logs through the diagnostic setting below, into the resource-specific tables: no shared key of the workspace in
    // the environment, and not the legacy Data Collector API of the destination log-analytics.
    appLogsConfiguration: {
      destination: 'azure-monitor'
    }
    // The Consumption profile only: no plan management fee, scale to zero, the monthly free grant. A Consumption-only
    // environment (no profiles) is a legacy type.
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
    zoneRedundant: false
  }
}

// The newest version of diagnostic settings, and the first with logAnalyticsDestinationType; there is no newer GA one.
#disable-next-line use-recent-api-versions
resource logs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'log-analytics'
  scope: environment
  properties: {
    workspaceId: logAnalyticsWorkspaceId
    // The resource-specific tables ContainerAppConsoleLogs and ContainerAppSystemLogs; not the HTTP logs.
    logAnalyticsDestinationType: 'Dedicated'
    logs: [
      {
        category: 'ContainerAppConsoleLogs'
        enabled: true
      }
      {
        category: 'ContainerAppSystemLogs'
        enabled: true
      }
    ]
  }
}

output id string = environment.id
output name string = environment.name
