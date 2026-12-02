// One Container App of an existing environment: one container on the Consumption profile (0.25 vCPU, 0.5 GiB) with a
// public ingress on 8080, its own user-assigned identity and plain environment variables. mcp.bicep is the same for the
// MCP server, with its custom domain; this one is generic, for the services of the exhibition playground
// (exhibition.bicep), which keep their default host names.
//
// No secret: every setting is an environment variable, so the app has no secrets block. The image is public and pulled
// without a credential.
//
// With deploymentPrincipalId, that principal gets Container Apps Contributor on this app only: enough for az containerapp
// update --image (a PATCH of the containers alone), and nothing on the environment, the identity or the group.

param name string
param location string
param tags object

@description('The name of the container in the app, e.g. director.')
param containerName string

@description('The image, e.g. ghcr.io/akobr/2s-exhibition-director:<commit>; the caller passes the one the app runs, once it exists.')
param image string

@description('The resource id of the app\'s user-assigned identity.')
param identityId string

@description('The resource id of the Container Apps environment (container-environment.bicep).')
param environmentId string

@description('The environment variables of the container, name to value. A value that is not a string is written as its text.')
param settings object

@description('0 scales to zero without requests; 1 or more keeps that many replicas, billed between requests too.')
@minValue(0)
@maxValue(10)
param minReplicas int

@minValue(1)
@maxValue(10)
param maxReplicas int

@description('cooldownPeriod: the seconds the last replica stays up after the last request (the platform\'s default is 300).')
@minValue(60)
@maxValue(1800)
param cooldownSeconds int

@description('The object id of the service principal that deploys images to this app; empty gives no role.')
param deploymentPrincipalId string = ''

var containerAppsContributor = '358470bc-b998-42bd-ab17-a7e34c199c0f'

// items() orders by name, so a run that changes nothing writes the same list: no what-if noise and no new revision.
var settingVariables = [for setting in items(settings): { name: setting.key, value: string(setting.value) }]

resource app 'Microsoft.App/containerApps@2026-07-01' = {
  name: name
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      // One revision serves at a time; a new image moves all traffic to its revision once it is ready. Until then the
      // old replica keeps running.
      activeRevisionsMode: 'Single'
      maxInactiveRevisions: 10
      ingress: {
        // Public, with no IP restriction: every request reaches a replica and wakes one from zero, a scanner's too. The
        // ingress appends the caller's address to X-Forwarded-For, which is what the app may trust of that header.
        external: true
        // The port of .NET's container images (ASPNETCORE_HTTP_PORTS).
        targetPort: 8080
        transport: 'auto'
        // HTTP is redirected to HTTPS; TLS ends at the ingress.
        allowInsecure: false
        traffic: [
          {
            latestRevision: true
            weight: 100
          }
        ]
      }
    }
    template: {
      containers: [
        {
          name: containerName
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: settingVariables
          // The health endpoints of Aspire.ServiceDefaults exist only in Development, so the probes check the port. In the
          // order Azure stores them (Liveness, Readiness, Startup), so a run that changes nothing writes the same template.
          probes: [
            {
              type: 'Liveness'
              tcpSocket: {
                port: 8080
              }
              periodSeconds: 10
              timeoutSeconds: 3
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              tcpSocket: {
                port: 8080
              }
              periodSeconds: 5
              timeoutSeconds: 3
              failureThreshold: 3
            }
            {
              // Up to 30 seconds to start listening; a configuration error stops the process before that.
              type: 'Startup'
              tcpSocket: {
                port: 8080
              }
              initialDelaySeconds: 1
              periodSeconds: 3
              timeoutSeconds: 3
              failureThreshold: 10
            }
          ]
        }
      ]
      // With minReplicas 0, zero replicas cooldownSeconds after the last request, and a request starts one: a cold start
      // of 10 to 30 seconds. Every 20 concurrent requests one more replica, up to maxReplicas; with maxReplicas 1 the rule
      // only wakes the app. A running replica is billed at the active rate while minReplicas is 0.
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        cooldownPeriod: cooldownSeconds
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '20'
              }
            }
          }
        ]
      }
    }
  }
}

resource deployment 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(deploymentPrincipalId)) {
  name: guid(app.id, deploymentPrincipalId, containerAppsContributor)
  scope: app
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', containerAppsContributor)
    principalId: deploymentPrincipalId
    principalType: 'ServicePrincipal'
  }
}

output name string = app.name
@description('The default host name of the app, e.g. prod-2sx-crm-ca.<unique>.swedencentral.azurecontainerapps.io.')
output fqdn string = app.properties.configuration.ingress.fqdn
