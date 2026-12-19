# 42.Testing.UI.Automation.Reporting.Repository

**Repository mode** of the 42 UI automation framework: the test cases are markdown files in the repository, and the recordings go to the recording store (`Recording:Store`: a folder, or an Azure Blob container). Its system is `Repository`, next to Testiny or alone.

One file per case, in folders that mirror the tests, `cases/<folder of Tests>/<class>/<id>.md`, named after the case's id:

```markdown
---
id: SCH-TYP-06
title: "`schema type restore --version` stores an earlier version"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(type)
links:
  testiny: 491
---

## Preconditions

- A type schema of `unt` (v1), then another one (v2).

## Steps

1. Run `schema type restore unt --version 1`.
   Expected: refused with exit 2; no new version.
2. Run it again with `-f`.
   Expected: version 3 is stored.
```

- The front matter (YAML) needs `id` and `title`; `priority`, `test` and `links` are optional, and every other key is the suite's own (`RepositoryCase.Properties`). `## Steps` holds one ordered list numbered from 1; an indented `Expected:` line is a step's expected result. `## Preconditions` goes to the QA reviewer of recordings (`TestCaseDetails.Preconditions`); other text is a note for people.
- A link resolves by the case's id or by an alias of `links`, so `[TestCase(491)]` finds `SCH-TYP-06`. Publications, run summaries and the timelines and reviews of recordings name the case by its id. The step source is an `ILocalTestCaseStepSource` (`FindCaseId`), so a case system `Repository` compares the tests' cases by their own ids (`CaseSystem.CanonicalCaseId`) and its tools read the files without a snapshot.
- The step source reads `Reporting:Repository:CasesPath` (default `cases`, relative to the test assembly's directory) once per session; `CaseUrlTemplate` (`{CaseId}`, `{Path}`) links a case. A file that does not parse is a warning that names it and its line.
- The publisher puts each set into the store under `<case id>/`, video last, and never overwrites a file; the recording source reads the sets back. Both need `Recording:Store`.
- With `Reporting:Repository:Runs`, a reported run puts `runs/<yyyyMMdd-HHmmss>-<commit7>/results.jsonl` and `summary.md` into the store.

Register it in the project's setup, and configure the section and the store:

```csharp
public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [TestinyReporterProvider.Instance, RepositoryProvider.Instance];
```

```json
{
  "Reporting": { "Repository": { "CasesPath": "cases", "CaseUrlTemplate": "https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/{Path}" } },
  "Recording": { "Store": { "Kind": "Folder", "Folder": { "Path": "recordings" } } }
}
```

Check the files in a plain test of the suite: `RepositoryCases.Validate(path, tests, setup.TestManagementProviders)` returns the problems (each file parses and is named after its id, unique ids and aliases, no id another system reads, the file in the folder of its test, which links it, and a file for every repository link), with each test as a `RepositoryTest` (`RepositoryTest.Of(type, method, testsNamespace)`).

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), section "Test management".
