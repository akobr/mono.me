# Source generator chaining

## Overview

This review covers all phases of [source-generator-issue.md](../../source-generator-issue.md), option A. The Crumble generator now emits its grains in Roslyn's pre-compilation phase, so the Orleans generator sees them in the same compilation. Crumbs, grains and Orleans types live in one project, the Playground's workaround is gone, and the Orleans path can be packed and used from NuGet. Rider turned out to need a fallback that the plan did not foresee.

The first sections describe the state on 2026-11-04. Notes marked **Later** point to what has changed or turned out to be wrong since. What can be checked automatically was checked again on 2026-12-21, see [Recheck](#recheck-on-2026-12-21).

## What Was Done

### Phase 0: the gates

| Gate | Result |
|---|---|
| Visual Studio with Roslyn 5.9 | **Not tested.** Only Visual Studio 2022 17.14 (Roslyn 4.14) is on the machine, which is too old to load this generator or the previous one. **Later:** passed, see the follow-up checks. |
| Stand-in for Visual Studio | **Passed**, with the Roslyn language server of the VS Code C# extension (Roslyn 5.12), driven over LSP, on the package consumer and on the real `Examples` project. Generated grains and the Orleans proxies resolved as symbols. An **unsaved** new crumb, used through its executor, gave no errors. A call to a crumb that does not exist did give `CS1061`, as a control. |
| Rider | **Failed, and passes with a fallback**, see below. Unsaved edits in the editor are not tested. |
| `dotnet watch` | **Passed.** A change to a crumb's body applied by hot reload. A new crumb restarted cleanly. See "Known limitations" for a harmless warning. |
| SDK 10.0.401 and Linux | **Passed** in the `mcr.microsoft.com/dotnet/sdk:10.0.401` container: the Playground builds with 18 proxies, and all tests pass. |
| Multi-silo | **Passed**, under Aspire with three replicas (`GET /dev`), and in a test across two silos. |

**The Rider finding.** Rider's engine runs generators on its own Roslyn build (assembly version 42.42.42.42), which does not have the API. That version number passes the compiler check, so the generator loaded and then failed with `TypeLoadException` when it initialized. This was tested with `jb inspectcode` 2026.2.4.1, Rider's engine on the command line. The Roslyn bundled with the installed Rider 2026.2.3.1 lacks the API too.

The plan treated a failure in Rider as a decision between IDEs. A fallback avoids that choice, because the two phases differ only in who sees the output:

- `PreCompilationOutput.TryRegister` catches `TypeLoadException` and `MissingMethodException`, and the generator then registers the same output in the standard phase.
- An editor only needs the declarations. Rider's builds use the SDK's compiler, which has the phase.
- With the fallback, `jb inspectcode` reports no errors, and the generated files appear in its analysis.

**Later: the cause given here is wrong**, see "Correction" in the follow-up checks on 2026-12-21. A second finding came from the same test: Rider's worker does not bind attributes from references, so `ForAttributeWithMetadataName` finds nothing there. This also affects Orleans's own `[GenerateSerializer]` discovery, and is not specific to Crumble. The first version of the validator therefore reported false `CRUMB0002` errors in Rider's log. The comparison of the reader and the compiler now runs only when the pre-compilation phase exists. The syntax-only reader was an advantage here, because it does not depend on that binding.

### 1. Raise the Roslyn pin

`src/Crumble/SourceGenerator.Orleans/Directory.Packages.props` is on 5.9.0, with a new comment, and the matching line in `CLAUDE.md` is updated. The suppression of `RSEXPERIMENTAL007` covers only the two registration calls in `PreCompilationOutput`, the one class that touches the API. Keeping the pin separate means a later Roslyn upgrade of the repository tools does not raise the minimum for users. On the machine, Roslyn 5.6.0 was checked and does not have the API, so 5.9.0 is the first stable package that does.

### 2. Pass the sources to the generator

Added `src/build/42.Crumble.SourceGenerator.Orleans.targets`, packed under `build/`, as planned. `Examples.csproj` and the integration test project import it, because a `ProjectReference` does not bring build files.

### 3. Split the generator

| Type | Responsibility |
|---|---|
| `GrainSourceGenerator` | The pipeline, and choosing the phase |
| `PreCompilationOutput` | The experimental API, and detecting when it is missing |
| `Discovery/CrumbSyntaxReader`, `NestedTypeQualifier`, `CrumbKeyCalculator` | Crumbs from syntax |
| `Model/*` | Models without symbols or syntax, with `EquatableArray` |
| `Emit/CrumbFileEmitter`, `CrumbAssemblyEmitter`, `GeneratedCode` | The output |
| `Validation/CrumbValidator`, `CrumbDiagnostics` | The semantic checks |

Deviations from the plan:

- The generator no longer references `Abstractions`. It used that only for `nameof`, so the generator package has no dependencies.
- Generated code imports nothing of its own. Everything except the user's types is written with `global::`, so a user's `using` or alias cannot clash with it.
- An executor's constructor exposes `GrainFactory` as a property, because primary constructor parameters are visible only in the part that declares them. **Later:** the executor has a normal constructor and two private fields instead, see the code review.
- `[GeneratedCode]` on an executor sits only on the part in `CrumbExecutors.g.cs`. A test with a partial class found that it cannot repeat across parts.

### 4. Read crumbs from syntax

As planned, including the rewriting of nested types (`List<InputData>` becomes `List<Orchestrator.InputData>`). Overloads in one class part get a suffix on their grain name, derived from the parameter types as written.

### 5. Lay out the output per source file

As planned, with one change: the hint name is made from the class name and a hash of the crumbs, not from the file path. An absolute path differs between machines and would end up in deterministic builds.

`AddCrumbs()` goes in the longest namespace common to all crumbs, or the first one in ordinal order when they share none. `CrumbKeys` is now per namespace, which is what lets two classes of the same name coexist. **Later:** this holds for the compiler only. If their crumbs also share a method name, the silo does not start, see the code review.

### 6. Add diagnostics

All eight planned diagnostics are implemented, and two are new:

- `CRUMB0009` (warning): the host has no pre-compilation phase, so Orleans cannot see the grains. It is harmless in an editor, and its purpose is to name the cause if this ever happens in a real build.
- `CRUMB0010` (error): a type nested in a base class must be qualified. The plan listed this case without an id.

`CRUMB0002`, `CRUMB0005` and `CRUMB0009` are reported without a location, because the models hold no positions: an edit that only moves a crumb should not invalidate its model.

### 7. Define crumb keys

As planned, in `CrumbKeyCalculator` and `MethodInfoExtensions.CalculateCrumbKey`. **Default keys changed once**, for example to `ChainedCrumbs.Second.d2daac45`. `IFlowClient` overloads taking a delegate now work, which also fixes a defect recorded in the planning document.

### 8. Simplify the Playground

The crumbs moved to `Playground/Examples/src`, along with `TimeBasedCrumbs.cs`. `Playground/Examples.Crumble` and `Playground/Crumble` are deleted and removed from `42.mono.slnx`. `Examples.csproj` has no custom targets.

`Orchestrator.InputData` got `[GenerateSerializer]`, because the new `CRUMB0007` pointed at the existing runtime failure. `Orchestrate(IFlowClient)` still warns, because it needs the injected parameters of milestone 2 in [planning.md](../../planning.md).

### 9. Add tests

| Project | Tests | Covers |
|---|---|---|
| `SourceGenerator.Orleans/test` | 74 | Both generators together in a driver; every input from the old defect table; each diagnostic; the fallback; incremental caching; repeatable output; key parity with reflection |
| `Runtime.Orleans/testint` | 8 | An in-process cluster of two silos: chains, models across silos, placement across silos, one call at a time, `IFlowClient` by key and by delegate |

`Microsoft.Orleans.CodeGenerator` and `Microsoft.Orleans.TestingHost` are new central package entries.

### 10. Update the documentation

Updated `docs/Crumble/concept.md`, `architecture.md` and `planning.md`, `docs/42for.net/crumble/introduction.md` and `deployment.md`, and the Crumble section of `CLAUDE.md`.

### Packaging

`Volume.Abstractions`, `Abstractions`, `Runtime.Core`, `Runtime.Orleans` and `SourceGenerator.Orleans` are packable. `Runtime.Orleans` now builds as `42.Crumble.Runtime.Orleans`, the name the docs use. `MessageModel` got `[GenerateSerializer]`, replacing its `TODO`.

A project outside the repository, with the two packages and no custom build logic, built with no warnings and ran a crumb chain on a local silo.

### Compile time

The plan's measurements came from the spike, and were not repeated with the final generator. The real generator also emits keys and trigger registration. **Later:** measured, see the recheck.

## Known limitations

- **`dotnet watch` warnings.** It prints "Duplicate source file" for each source file, because they are both `Compile` items and additional files. This is only a warning from its workspace, and hot reload still works.
- **Overloads across parts of a partial class.** An overload in another file of the class gets the same grain name, which is `CS0101` in generated code. With the same parameter count, `CRUMB0005` also reports it. **Later:** `CRUMB0012` reports every such case and names the crumbs.
- **`CRUMB0009` in Rider's log.** Rider logs `CRUMB0009` as "Roslyn Source Generator error" in its own log. It did not appear in the `jb inspectcode` results, but how the Rider editor shows it has not been checked.

## Follow-up checks on 2026-11-05

After Visual Studio 2026 and a current Rider were installed, the open gates were run against them.

**Visual Studio 2026 18.11 Enterprise (Roslyn 5.11)**, driven through its automation API in a separate instance, on a sample project with project references to the generator and the runtime:

| Step | Error List |
|---|---|
| Sample open, crumb file as saved, using the generated `IChainedCrumbsExecutor` | No items |
| Unsaved: a new crumb, called through its executor | `CS1061`, the executor has no such member yet |
| The same after saving | No items |
| Control, unsaved: a call to a crumb that does not exist | `CS1061` |
| Build inside Visual Studio | Succeeded, with a proxy for each of the three grains, and no items |

So the pre-compilation path works in Visual Studio itself, in the editor and in its build. The unsaved case differs from the Roslyn language server, which picked up the new crumb without a save. The likely reason is Visual Studio's default "Balanced" source generator mode, which runs generators on save and build, but this was not confirmed by switching the option. **Later:** confirmed in another way, see the recheck.

**Rider 2026.2.4.1**, through `jb inspectcode` of the same version on the real `Examples` project: no errors, no `CRUMB` items, and the generated files in its analysis. Its bundled Roslyn still lacks the API, so it uses the fallback, and its log has the one `CRUMB0009` line.

## Follow-up checks on 2026-12-21

**Rider 2026.3.2 has the API.** Its own Roslyn is now a 5.12 build (assembly version still 42.42.42.42) with `RegisterPreCompilationSourceOutput`. `jb inspectcode` 2026.3.2 ships byte-identical Roslyn files, and there the Orleans generator sees the generated grains: a reference to the proxy `Proxy_IChainedCrumbsFirstGrain` resolves, and in 2026.2.4.1 it does not. The Playground has no errors in either version.

**Correction: why Rider finds no attributes.** "The Rider finding" above says that Rider's worker does not bind attributes from references, and that this is not specific to Crumble. Both are wrong. A diagnostic generator showed that all references are there, but the project's source files are not. The engine drops a source file from the generators' compilation when the file is also an additional file, and `42.Crumble.SourceGenerator.Orleans.targets` adds every source as one. Without that file, the sources are back and `ForAttributeWithMetadataName` finds the crumbs. Both versions of Rider do this.

`CRUMB0002` came with 2026.3.2, because the validator took the phase as proof that the compilation is complete.

**The fix.** Rider loads a project with `BuildingByReSharper` and `SkipCompilerExecution` both `true`. In that case the targets file passes no sources as additional files, only itself as a marker. The generator then reads the crumbs from the compilation, with the same `CrumbSyntaxReader`, and writes them in the standard phase.

| In a project with crumbs, in Rider's engine | 2026.2.4.1 before | 2026.3.2 before | Both after |
|---|---|---|---|
| Executors and grains of crumbs | Resolve | Resolve | Resolve |
| Orleans proxies of crumb grains | Missing | Resolve | Missing, only builds need them |
| Orleans proxies of grains written by hand | Missing | Missing | Resolve |
| `[GeneratedRegex]` | Error, no implementation | Error, no implementation | Resolves |
| Diagnostics in Rider's log | One `CRUMB0009` per project | A false `CRUMB0002` per crumb | The same as in a build |

- **Why a marker and not a compiler-visible property.** A property was tried first. MSBuild writes it to a file in `obj` that real builds share, so each project load in Rider changed a compiler input of the next build, and a build running at the same moment could have lost its proxies.
- **Builds started by Rider** should run the compiler without `SkipCompilerExecution`, and so get the proxies. This was tested on the command line with `BuildingByReSharper` set, not from Rider itself.
- **The older fallback stays** for a host without the phase that is not Rider, and still reports `CRUMB0009`.
- **Tests:** 11 new ones, 85 in total. They cover reading the compilation with and without the phase, the same output as in a build, validation, incremental caching, and what the targets file passes for a build, Visual Studio and Rider. The last group runs `dotnet msbuild` on `test/Assets/Consumer.proj`.

## Code review on 2026-12-21

CodeRabbit left 12 comments on pull request 270. Each one about the generator was first turned into a test against the unchanged code. Eleven were right.

| Finding | Change |
|---|---|
| Names escaped with `@` gave `I@classExecutor`, and keys that reflection does not compute | The models hold names as reflection sees them. A name gets its `@` back only where it is written alone and is a keyword |
| `System.Collections.Generic.List<Input>` and `Alias::List<Input>` left the nested `Input` unqualified | `NestedTypeQualifier` visits the type arguments of every part of a name |
| A task was recognised by its last name only: an own type named `Task` was awaited, and an alias of `Task<int>` was not | `FrameworkTypeReader` compares the whole written name and follows the aliases of the file |
| A `string` alias with `[MessageAction]` got the whole `MessageModel`. So did `string?` | The same reader decides what is a string |
| Two overloads shared an identity, so a problem of one could hide behind the other | The identity has the parameter types as written, instead of their number |
| A crumb named `GrainFactory` or `ContextKey` clashed with members of the executor | The executor has two private fields that start with `__`, which C# reserves for generated code |
| `CRUMB0007` warned about enums | Enums are left out. A new cluster test sends one to a crumb and back |
| The cluster was not disposed when stopping it failed, and the counter of concurrent calls could lose its peak | Fixed in the cluster tests |
| The documentation said that triggers start crumbs, and that a context key isolates chained calls | Corrected in `architecture.md` and `concept.md` |

**`CRUMB0011` (error) is new.** Syntax alone cannot tell an alias from another file, or a type of the user named `Task` in the same namespace. The validator now asks the reader how it understood the return type and the input of a message trigger, compares that with the semantic model, and reports a difference with the full name to write.

**A second round** on the fixes found two more, both right:

- A global alias named `Task` for `Task<int>` was still read as a task without a result, so the result was lost. `CRUMB0011` now also compares whether there is a result.
- `Order.ItemAdd` and `OrderItem.Add` in one namespace both give the grain `OrderItemAddGrain`, and the build failed with `CS0101` in generated code. The new `CRUMB0012` (error) names both crumbs. It also covers overloads across parts of a partial class, listed under "Known limitations". The names are not made unique automatically, because each file is generated on its own, and because Orleans identifies a grain by its name.

**Found while checking this, not fixed:** the same class and method name in two *namespaces* compiles, but stops the silo at startup, because the Orleans grain type has no namespace. Section 5 above says that such classes can coexist, which is true for the compiler only. It is recorded in [planning.md](../../planning.md).

**Not changed:** a type nested in another part of a partial class. The reader sees one file at a time, so it cannot qualify such a name, but `CRUMB0010` already stops the build and gives the name to write. This had no test, and now has one, also for the case where the simple name would find a different type.

**A limit of Orleans, found on the way.** The Orleans generator does not escape names in its own output, so no grain can be in a namespace that contains a keyword, such as `@event`, or use a model nested in a class with such a name. This is the same for a grain written by hand. The Crumble output for these is right, and is tested without the Orleans generator.

**Tests:** 136 for the generator and 9 on the cluster.

## Recheck on 2026-12-21

The checks that can be automated were run again on commit `5920ae472`, in a separate clone.

| Check | Result |
|---|---|
| SDK 10.0.401 on Linux, in the container | The Playground builds with 18 proxies, 136 and 9 tests pass |
| Aspire with three replicas | `GET /dev` returns the text of the second crumb in the chain |
| Package consumer outside the repository | Builds with no warnings, and the chain runs on a local silo |
| `dotnet watch` on that consumer | A changed crumb body applies by hot reload, a new crumb restarts the application, and the "Duplicate source file" warning is still there |
| `jb inspectcode` 2026.2.4.1 and 2026.3.2 on `Examples` | No errors, and only the expected `CRUMB0007`, as in a build. No `CRUMB0002` or `CRUMB0009` in the logs |
| Roslyn packages | nuget.org has no stable version between 5.6.0 and 5.9.0 |

**The Playground in Visual Studio 2026 18.11.3**, all its projects, in a separate instance with its own profile and default options:

| Step | Error List |
|---|---|
| Opened, before any build | No errors |
| Control, unsaved: a call to a crumb that does not exist | `CS1061` |
| Unsaved: a new crumb, called through its executor | `CS1061`, and still there after 36 seconds |
| **Another** file of the project saved, the crumb still unsaved | No errors |
| Build inside Visual Studio, with the old output deleted | Succeeded, 18 proxies, only `CRUMB0007` |

**The Balanced explanation is right.** Saving a different file made the unsaved crumb appear, so the generator does see unsaved text. It only waits for a save or a build to run, which is what the Balanced mode does. The option itself was not switched, because Visual Studio can sync it to the account. An edit made a few seconds after opening the solution gave no error at all, probably because the generator had not run before it.

**Compile time**, for the plan's 500 crumbs in 50 classes plus 300 unrelated classes. It is the median of six runs on a warm compiler server:

| | Compiler time | Orleans generator | Crumble generator |
|---|---|---|---|
| The spike, from the plan | 1.95 s | 0.52 s | 0.03 s |
| The final generator | 1.42 s | 0.52 s | 0.07 s |

Keys, registrations and validation double the time of the Crumble generator, which is still about 5% of the compilation. The two totals were measured at different times with different test projects, so they do not show that the final version is faster.

**Builds started by Rider.** In Rider's own files, only the component that loads projects mentions `SkipCompilerExecution`, apart from the .NET SDK it ships. This fits the assumption that its builds run the compiler, but does not prove it.

## Still to verify

Both need Rider's window:

- Its editor with unsaved edits: add a crumb without saving and call it through its executor.
- That a crumb runs after a build started from Rider.

The spike projects from the plan were temporary, and have been deleted.
