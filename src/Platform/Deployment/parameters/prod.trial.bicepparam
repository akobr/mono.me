// The paid services of the credit period in production (424-245; runbook, "The credit period"), deployed as the stack
// prod-2s-trial, never as a plain deployment:
//
//   az stack sub create --name prod-2s-trial --location swedencentral --template-file trial.bicep `
//     --parameters parameters/prod.trial.bicepparam --action-on-unmanage deleteResources --deny-settings-mode none --yes
//
// Ending the trial: enabled = false, commit through a pull request, and run the same command. Keeping one service:
// leave enabled = true and set the switches of the others to false. A kept service belongs in main.bicep later (a
// follow-up issue); its trial switch goes off once it is there.

using '../trial.bicep'

param environment = 'prod'
param location = 'swedencentral'
param regionCode = 'eusec'

param apiHostName = 'api.2s.42for.net'

// The master switch: true from 5 December 2026, false since the end of Defender's free trial (4 January 2027). Setting
// it back to true switches on every service whose own switch below is true.
param enabled = false

param availabilityTestEnabled = false
// The plans' free 30-day trial ran until 4 January 2027; from then on they are charged, so this stays false also when
// enabled goes back to true for another service.
param defenderEnabled = false
param keyVaultAuditLogsEnabled = false
param cosmosRequestLogsEnabled = false
param storageLogsEnabled = false
param alertsEnabled = false

// West Europe, North Europe, East US: two in Europe, one across the Atlantic. About 16.70 USD a month for the three.
param availabilityTestLocations = [
  'emea-nl-ams-azr'
  'emea-gb-db3-azr'
  'us-va-ash-azr'
]

// The receiver of the alerts, from the same variable as main.bicep's; only needed while alertsEnabled is on.
param ownerEmail = readEnvironmentVariable('PLATFORM_OWNER_EMAIL', '')
