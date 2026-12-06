# MCP find_annotations through the API's Name Queries

Linear: [424-132](https://linear.app/424fun/issue/424-132/mcp-find-annotations-filter-with-the-apis-name-queries-instead-of-in), a follow-up of 424-97 (typed annotation name queries, PR #140).

Line numbers refer to the tree this plan was written against (`63ed4d860`). No application code is changed by this document. The CodeRabbit coding plan attached to the issue (`2026-11-24 MCP find_annotations.md`) was read as a second opinion; where this plan differs from it, the reason is given.

## Problem

`find_annotations` reads every page of a typed list without name queries and matches the names of the keys in the MCP host. Before 424-97 that was needed, because the API dropped its name queries. Now the API filters every typed list, so the host reads, deserializes and re-reads far more than it returns: an API page holds up to 1,000 annotations, and the host hands out 50 at a time (`HostPage.DefaultLimit`), reading the same full page again for every host page of it.

## Current State

### The tool

- `AnnotationTools.FindFilters` (`Mcp/src/Tools/AnnotationTools.cs:36-45`) lists the filters each type takes: `rst` responsibility; `sbt` subject; `unt` responsibility; `usg` subject and responsibility; `cnt` subject and context; `exe` subject, responsibility and context; `uxe` subject, responsibility, context and unit.
- `PatternTimeout` (line 62) is 100 ms per name.
- `FindAnnotations` (lines 108-205):
  - its `[Description]` (lines 109-117) says that an exact name is compared ignoring case, that `^...`/`...$` is a .NET regular expression (case-sensitive; `(?i)` ignores case), that a pattern that takes too long is refused, and that every annotation of the type is read and matched page by page;
  - `Filter` builds a predicate per filter (lines 134-140), then a filter the type does not take is refused (lines 142-149);
  - the comment at lines 154-157 explains why the API's queries are not used;
  - the dispatch (lines 158-195) calls one of seven typed SDK methods with every name query `null`;
  - the reader (lines 197-202) filters each API page with `Matches` before `ApiPageReader.ReadAsync` takes the host page.
- `Filter` (lines 549-594): blank is no filter; a value is trimmed; a leading or trailing `%` is a `ToolInputException`; a value that starts with `^` or ends with `$` is `new Regex(text, RegexOptions.None, PatternTimeout)` (an `ArgumentException` becomes a `ToolInputException`, and a `RegexMatchTimeoutException` while matching too); any other value is compared with `OrdinalIgnoreCase`.
- `Matches` (lines 596-606) parses the item's `AnnotationKey` and matches `ResponsibilityName`, `SubjectName`, `ContextName` or `UnitName`.
- `ApiPageReader` (`Mcp/src/Tools/ApiPageReader.cs`) skips up to five empty pages per call (`MaxEmptyPages`); its comment (lines 3-6) names the filtering of `find_annotations`. `HostPage` (`Mcp/src/Tools/HostPage.cs`) keeps `(ApiToken, Offset)` in its cursor; `Take` hands out a continuation token for the rest of the page or for the API's next page, so a short or empty page with an API token already gets one.
- API errors: `StorytellerCallFilter` (`Mcp/src/Tools/StorytellerCallFilter.cs:131-135`) turns every `Sdk.ApiException` into `ApiErrors.ToResult` and logs it as a warning; a `ToolInputException` (lines 141-144) becomes `ToolResults.Error(message)`. `AnnotationGuards` already maps a status-filtered `ApiException` to a `ToolInputException` (`AnnotationGuards.cs:101-110`).

### The SDK

`Sdk.NSwag/src/ApiSdk.g.cs:6415-6494` (`IAnnotationsApiClient`), the name queries in their positional order:

| Type | Method | Name-query parameters |
| --- | --- | --- |
| `rst` | `GetResponsibilitiesAsync` | `nameQuery` |
| `sbt` | `GetSubjectsAsync` | `nameQuery` |
| `unt` | `GetUnitsAsync` | `responsibilityNameQuery` |
| `usg` | `GetUsagesAsync` | `responsibilityNameQuery`, `subjectNameQuery` |
| `cnt` | `GetContextsAsync` | `subjectNameQuery`, `nameQuery` |
| `exe` | `GetExecutionsAsync` | `responsibilityNameQuery`, `subjectNameQuery`, `contextNameQuery` |
| `uxe` | `GetUnitsOfExecutionAsync` | `responsibilityNameQuery`, `unitNameQuery`, `subjectNameQuery`, `contextNameQuery` |

### The API (424-97 is in the base)

- `NameQuery` (`Backend.Core/src/Annotating/NameQuery.cs`): the text is trimmed; `^...`/`...$` is a pattern of at most 256 characters (`PatternMaxLength`) on `RegexOptions.NonBacktracking | CultureInvariant`, with a 50 ms match timeout and a 250 ms budget per request; `%...`/`...%` is a contained text; anything else an exact name; exact and contained compare ordinally. A pattern that is too long, invalid or unsupported (backreferences, lookarounds, atomic groups, conditionals, a too large automaton) is `400 InvalidQuery` before the read; the timeout or the budget is the same `400` while a page is filtered. The messages name the API parameter (`The nameQuery pattern has 300 characters, …`).
- `AnnotationsHttp` (`Api.Functions/src/V1/AnnotationsHttp.cs:711-1112`) maps every parameter of the table above to the matching name of the model (`Name`, `ResponsibilityName`, `SubjectName`, `ContextName`, `UnitName`; for `exe`, `contextNameQuery` is the execution's `Name`). An exact `nameQuery` of `rst`/`sbt`, an exact `responsibilityNameQuery` of `unt`/`usg`/`exe`/`uxe` and an exact `subjectNameQuery` of `cnt` narrow the read to one partition (lines 756, 810, 866, 924, 984, 1041, 1101). A pattern does not.
- `CosmosAnnotationService` reads one Cosmos DB page per request (`MaxItemCount = PageSize`) and filters it in memory, so a filtered page can be short or empty and still carry a continuation token. A token whose Cosmos DB part does not belong to the query (for example of another partition) is `400 InvalidQuery` "The continuation token is not valid; list again without it." (`Backend.CosmosDb/src/Annotating/CosmosAnnotationService.cs:32, 905-912`).
- `docs/Platform/Storyteller/annotation-lifecycle.md:50` documents all of it under **Name queries**.

### Tests and docs

- `Mcp/test/AnnotationToolsTests.cs`: `FindAnnotations_MatchesTheNamesInTheHost_NotThroughTheApiQueries` (lines 459-480) expects every query `null`; `FindAnnotations_PagesTheMatches_AcrossApiPages` (482-501) filters in the host; `FindAnnotations_PatternThatTakesTooLong_IsAnInputError` (503-511) relies on the host timeout; `FindAnnotations_FilterTheTypeDoesNotTake_IsRefused` (513-520); `FindAnnotations_InvalidPattern_IsRefused` (522-528) with `^(prod` and `%prod`.
- `docs/Platform/Storyteller/mcp.md:356` says the tool matches in the server with a 100 ms timeout and does not use the API's name queries.

## Proposed Changes

### 1. Filters become name queries

In `AnnotationTools.cs`, `Filter` returns the query text instead of a predicate (`private static string? NameQuery(string? value, string parameter)`):

1. `null` for a blank value;
2. the value trimmed;
3. a leading or trailing `%` stays a `ToolInputException`, unchanged. The API would take it as a contained text compared case-sensitively, a third case rule next to the exact name and the pattern; contains can be its own change;
4. a value that starts with `^` or ends with `$` is sent as it is (trimmed): the API validates it. No local `Regex` is built: the API refuses constructs .NET accepts, so a local check would be partial and would duplicate its rules;
5. any other value is an exact name, sent as `^(?i)` + `Regex.Escape(value)` + `$`, so it still ignores case. If that pattern is longer than the API's 256 characters, the tool refuses the filter itself (`'{parameter}' is too long for an exact name …`): the caller gave a name, so a message about a pattern length it did not write would mislead. A local constant `NameQueryMaxLength = 256` with a comment that it is the API's `NameQuery.PatternMaxLength` (the MCP server does not reference Backend.Core). A valid name has at most 50 characters (`AnnotationNames.MaxLength`), so a real name never reaches it.

`PatternTimeout`, `Matches` and the local regex matching go. The refusal of a filter the type does not take runs before the conversion, as now (a refused filter fails first). The `System.Text.RegularExpressions` using stays (`Regex.Escape`, `InstantPattern`).

**Why an exact name ignores case (option 1 of the issue, as in CodeRabbit's plan).** The other option, the API's exact query, would narrow the reads of `rst`, `sbt`, `unt`, `usg`, `exe`, `uxe` (by responsibility or subject) and `cnt` (by subject) to one partition. But keys are case-sensitive, and an assistant often has a name in another case than the key ("CRM" for `rst.crm`). A case-sensitive exact name answers nothing then, and an assistant that takes "nothing found" for "it does not exist" may create `rst.CRM` next to `rst.crm`. The tool's published contract (an exact name ignores case) stays. The cost: the API still reads every page of the type for a pattern, as it did for the tool before; it now sends only the matches. The partition narrowing stays available to other clients (sform, the admin UI).

A side effect that helps: the tool never sends an exact query, so the API never narrows to a partition, and its continuation tokens are of the same query whatever the filters are. A host cursor taken with other filters is still accepted, as before this change.

### 2. The typed calls send the queries

The dispatch passes each query by a **named argument** (the positional order differs per type):

| Type | Tool filter → SDK parameter |
| --- | --- |
| `rst` | responsibility → `nameQuery` |
| `sbt` | subject → `nameQuery` |
| `unt` | responsibility → `responsibilityNameQuery` |
| `usg` | responsibility → `responsibilityNameQuery`, subject → `subjectNameQuery` |
| `cnt` | subject → `subjectNameQuery`, context → `nameQuery` |
| `exe` | responsibility → `responsibilityNameQuery`, subject → `subjectNameQuery`, context → `contextNameQuery` |
| `uxe` | responsibility → `responsibilityNameQuery`, unit → `unitNameQuery`, subject → `subjectNameQuery`, context → `contextNameQuery` |

`FindFilters` becomes the single table of this mapping: per type, the tool filter and the API parameter it is sent as (`(string Filter, string Query)[]`). The refusal message ("takes the filters … not …") and the input error of section 3 read the filter names from it. `unit` on `unt` stays refused: `…/units` has no unit name query, and taking it would bring the host matching back for one case (as in CodeRabbit's plan; it is not taken today either).

The reader returns the API's items and token as they are. `ApiPageReader`, `HostPage` (the cursor format, `Take`), the five empty pages, `Flag`, the view, the limit and `Summaries` stay. The host cursor stays stable: its offset now indexes the API's filtered page, and a re-read of the same API token with the same queries gives the same filtered items, as the host's filtering did before. The comment at lines 154-157 is replaced by one that says the filters are the API's name queries, an exact name an escaped, anchored pattern that ignores case, and that the API applies the rules and limits of its patterns.

### 3. `400 InvalidQuery` is an input error

Inside the reader delegate (so every page read is covered, the second to fifth of `ApiPageReader` too), a catch of `Sdk.ApiException<Sdk.ErrorResponse>` with `StatusCode == 400` and `Result.ErrorCode == "InvalidQuery"` (ordinal) throws a `ToolInputException`:

- the API's `Result.Message`, or a fixed text when it is blank (`The API refused the name query.`), and its `Result.Hint` when there is one;
- then, when filters were given, how they were sent, so the API's parameter names in its message map to the tool's: `find_annotations sends 'context' as nameQuery and 'subject' as subjectNameQuery.`

The message is copied: the API's message of a `400` is already shown by `ApiErrors.ToResult`, and a name query's message holds only the pattern the caller sent. Every other API error (another `400` code, a `400` without a typed body, a `5xx` with that code) propagates unchanged to `StorytellerCallFilter`. `ApiErrors` and `StorytellerCallFilter` do not change. The same `InvalidQuery` answers a continuation token the API refuses; its message says so ("list again without it"), and the mapping line still helps.

This differs from CodeRabbit's plan only in the added hint and mapping line, which name the tool's parameters.

### 4. Tests (`Mcp/test/AnnotationToolsTests.cs`)

Strict mocks, as the class uses:

- `FindAnnotations_SendsTheFiltersAsApiNameQueries` (a theory over the seven types, replacing `FindAnnotations_MatchesTheNamesInTheHost_NotThroughTheApiQueries`): every given filter arrives in its parameter and every other query is `null`; the type code in another case (`CNT`) still works; an item that does not match the filter text is returned, because the host no longer filters.
- `FindAnnotations_ExactName_IsSentAsAnEscapedPatternThatIgnoresCase`: `" northwind "` → `^(?i)northwind$`; `a.b+c` → `^(?i)a\.b\+c$`.
- `FindAnnotations_Pattern_IsSentAsItIs`: `" ^prod "` → `^prod`; `(?i)^prod$` unchanged.
- `FindAnnotations_ExactNameLongerThanAPattern_IsRefused`: no API call.
- `FindAnnotations_FilterTheTypeDoesNotTake_IsRefused` stays; `FindAnnotations_InvalidPattern_IsRefused` keeps `%prod` and `prod%`, with no API call; `^(prod` moves to the `400` tests; `FindAnnotations_PatternThatTakesTooLong_IsAnInputError` goes (the API's timeout is a `400 InvalidQuery`).
- `FindAnnotations_InvalidQuery_IsAnInputError`: a `400 InvalidQuery` becomes a `ToolInputException` with the API's message, the hint and the mapping line; also on the second page read (after an empty page).
- `FindAnnotations_OtherApiErrors_AreNotInputErrors`: `400 InvalidKey`, `500 InvalidQuery` and an untyped `400` propagate as `ApiException`.
- `FindAnnotations_PagesTheMatches_AcrossApiPages` rewritten with API-filtered pages: the same query on every call, the re-reads with a host offset included; an empty API page with a token followed by items (skipped in one call); a short page with a token still hands out a continuation token.

### 5. Documentation

- `docs/Platform/Storyteller/mcp.md:356`: the filters are the API's name queries ([Name queries](annotation-lifecycle.md) — linked to the section); an exact name ignores case (sent as an escaped `^(?i)…$` pattern, so it does not narrow the read to a partition); a pattern is case-sensitive unless it turns on `(?i)`, runs on the API's non-backtracking engine with its rules (no backreferences, lookarounds, atomic groups or conditionals, at most 256 characters, a 50 ms match timeout and a 250 ms budget per request); a refused pattern is an input error naming how the filters were sent; `%` is refused; a page can be short or empty and still have a continuation token. The 100 ms timeout and "does not use the API's name queries" go.
- The tool's `[Description]` says the same in short; the parameter descriptions stay.
- The comment of `ApiPageReader` (lines 3-6) no longer names the filtering of `find_annotations` in the host: the API filters pages.
- `docs/42for.net/platform/documentation/mcp.md` only lists the tool; no change.
