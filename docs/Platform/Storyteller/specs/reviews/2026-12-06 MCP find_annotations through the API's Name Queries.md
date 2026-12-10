# MCP find_annotations through the API's Name Queries

Linear: [424-132](https://linear.app/424fun/issue/424-132/mcp-find-annotations-filter-with-the-apis-name-queries-instead-of-in).

## Overview

This review covers all of [the spec](../2026-12-06%20MCP%20find_annotations%20through%20the%20API's%20Name%20Queries.md). The MCP tool `find_annotations` no longer reads every page of a typed list and matches the names in the host. It sends its `responsibility`, `subject`, `context` and `unit` filters to the typed lists' name queries, so the API sends only the matches. An exact name still ignores case: it goes as an escaped, anchored `^(?i)…$` pattern. A pattern (`^…` or `…$`) goes as it is, and `%` stays refused. A `400 InvalidQuery` of any page read becomes an input error with the API's message and how the filters were sent. The host cursor is unchanged. Four independent reviewers (the API contract, error handling, tests, docs) read the branch, and a skeptic checked each finding. No finding was about the code. Three were about the documents: a sentence of `mcp.md` (fixed, section 5), two statements of the spec (corrected in section 6), and the missing review, which is this file.

## What Was Done

### 1. Filters become name queries

`Mcp/src/Tools/AnnotationTools.cs`:

- `Filter` and `Matches` are replaced by `ToNameQuery(string? value, string parameter)`. It returns `null` for a blank value and trims the value. A leading or trailing `%` is a `ToolInputException` with the same message as before. A value that starts with `^` or ends with `$` is returned as it is. Any other value is returned as `"^(?i)" + Regex.Escape(value) + "$"`.
- When that pattern is longer than `NameQueryMaxLength` (256, the API's `NameQuery.PatternMaxLength`; the MCP server does not reference Backend.Core), the tool refuses the filter: `'{parameter}' is too long for an exact name ({n} characters): …`. The length counts the escaped name, so 250 plain characters pass and 126 dots (252 escaped) do not.
- `PatternTimeout` (100 ms) and the local `Regex` construction and timeout handling are gone. The API checks and runs every pattern.
- The refusal of a filter the type does not take runs on the raw values, before `ToNameQuery`. This changes the order for a filter that is both refused and malformed (section 6).

### 2. The typed calls send the queries

- `FindFilters` is now `Dictionary<string, (string Filter, string Query)[]>`: for each type, the tool's filter and the API parameter it is sent as, in the table of the spec. The refusal message reads the filter names from it, and so does the input error of section 3.
- The seven calls pass every argument by name (`nameQuery: responsibilityQuery`, `subjectNameQuery: subjectQuery, nameQuery: contextQuery` for `cnt`, `unitNameQuery: unitQuery` second for `uxe`, and so on), one argument per line.
- The reader returns the API's items and token as they are. `ApiPageReader`, `HostPage`, the five empty pages, `Flag`, the view, the limit and `Summaries` are unchanged.
- The comment above the dispatch now explains the name queries: the escaped `(?i)` pattern for an exact name, the API's rules and limits, the missing partition narrowing, and why the host cursor stays in place.
- The comment of `ApiPageReader` now says that the API filters the pages, the name queries of `find_annotations` included, and that a page can be short or empty and still have a token.

### 3. `400 InvalidQuery` is an input error

- The reader delegate wraps every read in `try`/`catch (Sdk.ApiException<Sdk.ErrorResponse> exception) when (IsInvalidQuery(exception))`, so the second to fifth reads of `ApiPageReader` are covered too. `IsInvalidQuery` matches status `400` and `Result.ErrorCode == "InvalidQuery"` (ordinal).
- `InvalidQueryMessage` builds the `ToolInputException` text from these parts, joined by spaces:
  - the API's trimmed `Message`;
  - its trimmed `Hint`, when there is one;
  - when filters were given, `find_annotations sends 'subject' as subjectNameQuery and 'context' as nameQuery.`, in the order of `FindFilters`.
- **Deviation from the spec:** when the API sends no message, the fixed text is `The API refused a name query or the continuation token (InvalidQuery).` and not `The API refused the name query.`, because the same code also answers a refused continuation token.
- Every other error is rethrown unchanged to `StorytellerCallFilter` and `ApiErrors.ToResult`: another `400` code, a `400` with no typed body, and a `5xx` that carries the code. `ApiErrors` and `StorytellerCallFilter` are unchanged.

### 4. Tests

In `Mcp/test/AnnotationToolsTests.cs`, a helper `TypedLists(page)` sets up the seven typed lists on the strict mock. For each call it records the continuation token and the name queries by their API names, in the SDK's order (`responsibilityNameQuery= unitNameQuery=^bill …`). It then answers `page(call, token)` with typed annotations, or throws. `ApiError` also takes a message and a hint.

| Test | What it pins |
| --- | --- |
| `SendsTheFiltersAsTheApisNameQueries` (9 cases) | the parameter of each filter for all seven types; `null` for the rest; `CNT` in upper case; blank filters; an item that does not match comes back, because the host does not filter |
| `SendsAnExactNameAsAnEscapedPatternThatIgnoresCase_AndAPatternAsItIs` | trimming; escaping `a.b+c` and a space; `^prod`, `prod$` and `(?i)^prod$` sent as they are |
| `ExactName_MatchesOnTheApisEngine_TheNameInAnyCase_AndNothingElse` | the sent pattern, run with the API's options (`NonBacktracking`, `CultureInvariant`), matches the name in any case and nothing longer or different |
| `ExactNameWhosePatternTheApiTakes_IsSent`, `ExactNameWhosePatternIsLongerThanTheApiTakes_IsRefused_WithoutACall` | the 256-character boundary, escaped characters counted |
| `FilterTheTypeDoesNotTake_IsRefused` | plus `rst` with subject `%northwind`: the refusal comes first |
| `PercentPattern_IsRefused_WithoutACall` | `%prod`, `prod%`, ` %prod% `: no call |
| `InvalidQuery_IsAnInputError_ThatSaysHowTheFiltersWereSent` | the message, the hint and the mapping line for `sbt`, `cnt` and `uxe` (`^(prod` moved here from the old pattern test) |
| `InvalidQueryWithoutFilters_IsTheApisMessageAlone`, `InvalidQueryWithoutAMessage_HasAFixedOne`, `InvalidQueryOnALaterPageRead_IsAnInputErrorToo` | a refused continuation token, the fallback text, and a refusal after an empty page |
| `OtherApiErrors_AreNotInputErrors`, `BadRequestWithoutAnErrorBody_IsNotAnInputError` | `400 InvalidKey`, `400` with no code, `500 InvalidQuery` and an untyped `400` propagate |
| `PagesTheApisMatches_WithTheSameQueriesOnEveryRead` | host pages over filtered API pages, with the same query on every read, the re-read with an offset included |
| `SkipsAnEmptyFilteredPage_AndKeepsTheTokenOfAShortOne`, `AfterTheEmptyPagesOfOneCall_AnswersNoItems_WithAContinuationToken` | an empty page skipped, a short page's cursor at the next API token, and the cursor after five empty pages |

`FindAnnotations_MatchesTheNamesInTheHost_NotThroughTheApiQueries` and `FindAnnotations_PatternThatTakesTooLong_IsAnInputError` are gone; the host no longer matches or times out. The MCP unit tests pass: 846 of 846.

### 5. Documentation

- `docs/Platform/Storyteller/mcp.md`: the `find_annotations` bullet now covers:
  - the name queries, with the parameter of each filter;
  - the exact name as `^(?i)<name>$`, and that it never narrows the read to a partition. The reviewers' finding: the first wording implied that every exact query narrows. The text now names the four that do: the name of `rst`/`sbt`, the subject of `cnt`, and the responsibility of `unt`/`usg`/`exe`/`uxe`;
  - the refusal of an exact name over 256 characters;
  - the API's rules for patterns (256 characters, the non-backtracking engine, 50 ms and 250 ms);
  - the `%` and type refusals;
  - the `400 InvalidQuery` input error and its mapping line;
  - short and empty pages.
  The 100 ms timeout and "does not use the API's name queries" are gone.
- The tool's `[Description]` says the same in short. The parameter descriptions are unchanged.
- `docs/42for.net/platform/documentation/mcp.md` only lists the tool, so it is unchanged.

### 6. Corrections to the spec

The spec stays as written. The reviewers found two statements that are wrong:

- **Current State, line references:** in `StorytellerCallFilter.cs`, the generic `catch (Sdk.ApiException)` that returns `ApiErrors.ToResult` is at lines 146-150 of `63ed4d860`, and `catch (ToolInputException)` is at lines 156-159. The spec cites 131-135 and 141-144.
- **Section 1, "as now":** before this change, `Filter` ran on all four filters before the refusal of a filter the type does not take. So `rst` with subject `%northwind` (or `^(prod`) failed with the `%` or regex message. Now the refusal runs first, and the same call fails with "takes the filters". The order is new and not "as now". It matters only for a filter that is both refused and malformed.

### Notes

- Fewer bytes, not fewer requests. The API reads one Cosmos DB page per request and filters it in memory. A pattern does not narrow its read to one partition, so the number of API requests to walk a type is the same as before. The gain is that each answer holds only the matches: an API page used to bring up to 1,000 whole annotations, and the host read it again for every host page of 50.
- An exact case-sensitive query would narrow the read, but the tool's exact names ignore case. A name in another case than the key ("CRM" for `rst.crm`) would then find nothing, and the assistant could take that as "it does not exist" and create a duplicate. The spec keeps case-insensitivity for this reason.
- The tool never sends an exact query, so the API never narrows to a partition. The API's tokens therefore belong to the same query whatever the filters are, and a host cursor taken with other filters is still accepted, as before.
