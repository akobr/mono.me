---
id: JRN-CFG-01
title: "A value set in the admin UI is what sform exports and the API returns"
priority: High
test: ConfigurationJourneyTests.Configuration_SetInTheAdminUi_IsExportedBySform
role: Owner
modes: [P]
---

## Preconditions

A new project, created by an Owner of the organization.

## Steps

1. In the admin UI, create a responsibility and save `{ "greeting": "Grüezi & \"welcome\"", "timeout": 30 }` as its configuration
   Expected: The toast "Configuration saved (v2)".
2. In the admin UI, create a machine with an API key and the scopes of "Runtime reader"
   Expected: The dialog shows the id and the API key once, and the list has the machine.
3. As the machine, run `sform story config export <key> --export first.json --format json`
   Expected: Exit code 0. The file has the saved greeting and the number 30, and no other key.
4. Read the resolved configuration from the API with the same API key
   Expected: Status 200, with the same document.
5. In the admin UI, change `timeout` to 45 and save
   Expected: The toast "Configuration saved (v3)".
6. As the machine, export the configuration again to `second.json`
   Expected: The file has the number 45 and the same greeting.
