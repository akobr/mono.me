// Change events (docs/Platform/Storyteller/change-events.md), only with changeEventsTriggerEnabled of main.bicep: the
// data-plane role of the API's identity on the database, granted in the run that switches the trigger on, before the run
// that switches the feature on (changeEventsEnabled). The change-feed trigger ProcessChangeRecords connects as the
// identity (CosmosDbChanges__*, set in functions.bicep), reads the change feed of organizations and writes its leases in
// leases. The rest of the API keeps the account key (CosmosDb__Connection), so nothing else changes.
//
// The containers events and leases are not created here: DbCreator creates them on its base run, while the account has no
// throughput limit (runbook, phase 11.2). A run with changeEventsTriggerEnabled = false leaves this role in place: an
// incremental deployment never deletes what a template no longer names (runbook, "Turning change events on").

@description('The Cosmos DB account (cosmos.bicep).')
param cosmosAccountName string

@description('The principal id of the API\'s managed identity.')
param principalId string

@description('The database DbCreator creates; the scope of the role, so the identity reaches no other database of the account.')
param databaseName string = '42.Platform.2S'

// Cosmos DB Built-in Data Contributor: read and write items and read the change feed, never create or delete containers
// (the trigger runs with CreateLeaseContainerIfNotExists = false).
var dataContributorRoleId = '00000000-0000-0000-0000-000000000002'

resource account 'Microsoft.DocumentDB/databaseAccounts@2025-04-15' existing = {
  name: cosmosAccountName
}

resource dataContributor 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2025-04-15' = {
  parent: account
  name: guid(account.id, principalId, dataContributorRoleId, databaseName)
  properties: {
    roleDefinitionId: '${account.id}/sqlRoleDefinitions/${dataContributorRoleId}'
    principalId: principalId
    scope: '${account.id}/dbs/${databaseName}'
  }
}

output roleAssignmentId string = dataContributor.id
