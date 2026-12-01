// The naming convention of the 2S Platform's Azure resources (docs/Platform/Deployment/decisions.md):
// {environment}-{product}-{name}-{type}; the resource group carries the region in place of the name, the globally
// unique names carry the company, and the storage account is the same parts without hyphens.

@export()
@description('The category of an environment: production now, development later.')
type environmentName = 'prod' | 'dev'

@export()
@description('Every resource name of one environment.')
type resourceNamesType = {
  resourceGroup: string
  budget: string
  identity: string
  logAnalytics: string
  appInsights: string
  cosmos: string
  storage: string
  keyVault: string
  functionPlan: string
  functionApp: string
  staticWebApp: string
  containerAppsEnvironment: string
  mcpApp: string
  mcpIdentity: string
  mcpBudget: string
}

@export()
@description('The names of one environment, e.g. resourceNames(\'prod\', \'2s\', \'42fornet\', \'eusec\').')
func resourceNames(environment environmentName, product string, company string, regionCode string) resourceNamesType => {
  resourceGroup: '${environment}-${product}-${regionCode}-rg'
  budget: '${environment}-${product}-budget'
  identity: '${environment}-${product}-api-mi'
  logAnalytics: '${environment}-${product}-log'
  appInsights: '${environment}-${product}-api-appi'
  cosmos: '${environment}-${product}-${company}-cdb'
  storage: toLower('${environment}${product}${company}sa')
  keyVault: '${environment}-${product}-${company}-kv'
  functionPlan: '${environment}-${product}-api-asp'
  functionApp: '${environment}-${product}-api-fa'
  staticWebApp: '${environment}-${product}-app-swa'
  containerAppsEnvironment: '${environment}-${product}-cae'
  mcpApp: '${environment}-${product}-mcp-ca'
  mcpIdentity: '${environment}-${product}-mcp-mi'
  mcpBudget: '${environment}-${product}-mcp-budget'
}

@export()
@description('The tags of every resource of an environment.')
func resourceTags(environment environmentName) object => {
  product: '2s-platform'
  environment: environment
  managedBy: 'bicep'
}

// The exhibition playground (docs/Platform/Deployment/runbook-exhibition.md) is a second group of resources, deployed and
// removed as one unit. The pattern above has no slot for a second group of the product 2s, so the playground is a
// product of its own, 2sx, and its names come from its own function and type.

@export()
@sealed()
@description('One name per service of the exhibition playground: the Director and the four applications.')
type exhibitionServiceNamesType = {
  director: string
  cad: string
  crm: string
  hr: string
  social: string
}

@export()
@sealed()
@description('Every resource name of the exhibition playground of one environment.')
type exhibitionResourceNamesType = {
  resourceGroup: string
  logAnalytics: string
  containerAppsEnvironment: string
  apps: exhibitionServiceNamesType
  identities: exhibitionServiceNamesType
  staticWebApp: string
  budget: string
}

@export()
@description('The names of the exhibition playground of one environment, e.g. exhibitionResourceNames(\'prod\', \'2sx\', \'eusec\').')
func exhibitionResourceNames(environment environmentName, product string, regionCode string) exhibitionResourceNamesType => {
  resourceGroup: '${environment}-${product}-${regionCode}-rg'
  logAnalytics: '${environment}-${product}-log'
  containerAppsEnvironment: '${environment}-${product}-cae'
  apps: {
    director: '${environment}-${product}-director-ca'
    cad: '${environment}-${product}-cad-ca'
    crm: '${environment}-${product}-crm-ca'
    hr: '${environment}-${product}-hr-ca'
    social: '${environment}-${product}-social-ca'
  }
  identities: {
    director: '${environment}-${product}-director-mi'
    cad: '${environment}-${product}-cad-mi'
    crm: '${environment}-${product}-crm-mi'
    hr: '${environment}-${product}-hr-mi'
    social: '${environment}-${product}-social-mi'
  }
  staticWebApp: '${environment}-${product}-app-swa'
  budget: '${environment}-${product}-budget'
}

@export()
@description('The tags of every resource of the exhibition playground of an environment.')
func exhibitionResourceTags(environment environmentName) object => {
  product: '2s-exhibition'
  environment: environment
  managedBy: 'bicep'
}
