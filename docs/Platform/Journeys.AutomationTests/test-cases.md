# Test Cases of the Journeys

The cases of the journey suite, `src/Platform/Journeys.AutomationTests/src`. A journey crosses the surfaces of the 2S Platform in one test: the admin UI, `sform` and the API. The cases are only in their case files, `cases/<folder of Tests>/<class>/<id>.md` next to this page, in the format of [42.Testing.UI.Automation.Reporting.Repository](../../Libraries/Testing/UI.Automation.Reporting.Repository/package-readme.md). The plan is [2026-12-21 Journeys](../../Libraries/Testing/UI.Automation/specs/2026-12-21%20Journeys.md).

Each case file links its test by `test`, and the test links the case by `[TestCase("<id>")]`. The suite's checks compare the files with the tests and with this page: every case file is in the table, and the table links no other file.

## Configurations

| Id | Title | Test |
|---|---|---|
| [JRN-CFG-01](cases/Configurations/ConfigurationJourneyTests/JRN-CFG-01.md) | A value set in the admin UI is what sform exports and the API returns | `ConfigurationJourneyTests.Configuration_SetInTheAdminUi_IsExportedBySform` |
