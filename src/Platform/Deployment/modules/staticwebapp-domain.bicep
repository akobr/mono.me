// The custom domain of a Static Web App, as domains.bicep binds the admin UI's: the CNAME of the host name to the app's
// default host name validates the domain, and the free certificate follows. A module of its own, so that a template at
// subscription scope (exhibition.bicep) can bind the domain only once the record exists.
//
// A child resource of the app: a later run without this module leaves a bound domain as it is.

param staticWebAppName string

@description('The host name to bind, e.g. exhibition.2s.42for.net; its CNAME must point at the app\'s default host name.')
param hostName string

resource staticWebApp 'Microsoft.Web/staticSites@2025-03-01' existing = {
  name: staticWebAppName
}

resource domain 'Microsoft.Web/staticSites/customDomains@2025-03-01' = {
  parent: staticWebApp
  name: hostName
  properties: {
    validationMethod: 'cname-delegation'
  }
}

output status string = domain.properties.status
