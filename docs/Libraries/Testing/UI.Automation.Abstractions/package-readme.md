# 42.Testing.UI.Automation.Abstractions

The engine-neutral contracts of the 42 UI automation framework (Playwright, TUnit, Testiny, BrowserStack):

- `[TestCase(1234)]` links a test (or a test class) to a case of a test management system: Testiny's `1234`, or a case file's `"SCH-TYP-06"`; `System = "Testiny"` restricts the link to one system.
- `AutomationCategories`: the category names every engine adapter uses (`Elementary`, `Serial`, `Maintenance`, `Area-<area>`).
- The records of a run: `TestRunDescriptor`, `TestIdentity` (with the `Variant` of a test of JSON models), `TestResultReport` with `TestOutcome`, `TestFailure` and `TestArtifact` (its `ArtifactKind`, among them `InputModel` and `OutputModel` for an attempt's `input.json` and `output.json`), `TestRunSummary`, and the property names in `TestRunProperties`.
- **Test management**: `ITestManagementProvider` (`System`, and `NormalizeCaseId`, the canonical form of a case id or none for an id the system does not read) is the base of one contract per capability, which a provider implements as its system can:
  - `ITestRunReporterProvider`: the reporter (`ITestRunReporter`: `StartAsync`, `ReportAsync` with batches, `CompleteAsync`, `RunUrl`) and `TransientReporterException` for failures worth another attempt;
  - `ITestCaseStepSourceProvider`: the steps, title, link and preconditions of a case (`ITestCaseStepSource`, `TestCaseDetails` named by the case's own id); a provider whose cases are files at hand says so (`ReadsLocalCases`), and its source is an `ILocalTestCaseStepSource`, whose `FindCaseId` gives the case of an id or an alias;
  - `ITestRecordingPublisherProvider`: publishing a recording (`ITestRecordingPublisher`);
  - `ITestRecordingSourceProvider`: reading the recordings of a case back, newest first (`ITestRecordingSource`).
- **Recording sets**: `RecordingSetName` (`case-<id>-<yyyyMMdd>-<commit7>`, and `case-<id>-<yyyyMMdd>-<commit7>-<variant>` for a variant of a test, with `_` for each `-` of the variant; read from its end, so an id may contain `-`, and an older name reads with `Variant` `null`), `RecordingSetFiles` (the files of a set with their suffixes, among them the input and output models `.input.json` and `.output.json`, the video last), `RecordingSet` (with its `Variant`, so two variants of one case, day and commit are two sets) and `RecordingSetFile`. Every publisher, store and player names sets so.
- **The recording store**: `IRecordingStore` (`ListAsync`, `PutAsync`, which never overwrites a file and throws `RecordingStoreConflictException`, and `OpenAsync`), `IRecordingStoreProvider` for a kind of store, `RecordingStorePaths`, and `RecordingStoreSets`, which writes a set into a store (the video last; a set whose video is there is not written again) and lists a case's sets.
- **The QA review**: `IRecordingReviewer`, its provider and the records of a review.

```csharp
[Test]
[TestCase(1234)]
public async Task SignIn_ShowsOrganizations() { … }
```

A provider or a store references this package only; the runtime (`42.Testing.UI.Automation.Runtime`) calls a reporter from a background dispatcher that batches, retries transient failures with back-off and never lets a reporter fail a test.

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), "Test management" and "Add a test management provider".
