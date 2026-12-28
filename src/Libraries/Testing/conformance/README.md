# The conformance suite of comparing recordings

Language-neutral JSON vectors of how two recordings of a test case are compared: which step is which, what makes two texts the same, and what the output models show differently. Two implementations run them, so a pull request's table and the page it links to say the same:

| Implementation | Where | Runs |
| --- | --- | --- |
| the recording player | `docs/42for.net/public/tools/recording-player/` (`recording-compare.js`, `output-compare.js`, `input-compare.js`, `comparison-text.js`) | everything |
| the output report of the recordings | `UI.Automation.Runtime`, `Models/Diff` | the texts, the steps and the outputs, also of `comparisons.json` |

`suite.json` holds the version and lists every file with its kind; `schema/` has a JSON Schema per kind. A runner fails on a kind that it does not know.

| File | Kind | Pins |
| --- | --- | --- |
| `rules.json` | `rules` | The thresholds, the patterns of what changes in every run, and the names of toast regions |
| `normalize.json` | `normalize` | The normalised form of a text and the generated names in it |
| `steps.json` | `steps` | Which step of an older timeline is which of a newer one |
| `outputs.json` | `outputs` | The changed lines of two output models, told once, and what counts |
| `comparisons.json` | `comparisons` | Everything that differs between two sets of `recordings/` |

`rules.json` is the source of the rules: `UI.Automation.Runtime` embeds it, and the page has a copy, `comparison-rules.js`, because its Content Security Policy allows no request for a JSON file. After a change of the rules run `node tools/comparison-rules.mjs` in `docs/42for.net`; a test fails while the two differ.

The patterns are in the part of the regular expression syntax that .NET and JavaScript read alike: `[0-9]` and not `\d`, `[0-9A-Za-z_]` and not `\w`, look-arounds and not `\b`, and groups as `$1` in a replacement.

## The recordings

`recordings/<set>/` has the timelines and the models of real recordings of the admin UI against its mock API, without their videos and without `allEvents`, which repeats the events. They hold mock data only (`example.com`, "Ada Lovelace", generated words); read every string of a set before you add it, because the repository is public. The two `sform-demo-*` are the terminal recording of `TerminalRecordingDemo` of the CLI's suite, before and after a change of its second step.

## Running it

```bash
(cd docs/42for.net && node --test test/comparison-conformance.test.mjs)
dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test --filter-class "*ComparisonConformanceTests"
```

A change of a rule changes the vectors that show it, with the version of the suite (see `schema/suite.schema.json`), in both implementations. Never change an expected result only to make a runner pass.
