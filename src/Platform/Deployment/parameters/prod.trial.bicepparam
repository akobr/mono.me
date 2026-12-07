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

// The master switch: true from 5 December 2026. After the credit period (7 December 2026) only Defender stays on;
// enabled = false once it goes off too.
param enabled = true

param availabilityTestEnabled = false
// The plans' 30-day trial is free (malware scanning, left off, would not be), so Defender stays on after the credit
// period, until about 4 January 2027; switch it off before then (enabled = false).
param defenderEnabled = true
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
