# Chaining the Crumble and Orleans source generators

Status: implemented on 2026-11-04, see the [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md). This plan is kept as written.

## Summary

**Recommendation:** generate Crumble's grains with Roslyn's `RegisterPreCompilationSourceOutput`. Source emitted this way is added to the compilation before other generators look at it, so the Orleans generator sees the grains as if you had written them by hand. Crumbs and grains can then live in one project, and the Orleans generator needs no changes.

This was tested in a scratch project against the real `Runtime.Orleans`. All 17 crumbs of the Playground got their Orleans proxies, and a sample of them ran through their executors on a live silo.

It has three costs:

- The Roslyn API is still marked experimental, although it is approved and the Razor generator in the SDK already uses it.
- This phase has no access to the compilation, so crumbs must be discovered from syntax, by reading the source files as additional files.
- Consumers need an SDK with Roslyn 5.9. SDK 10.0.403 works; SDK 10.0.204 does not.

**IDE behaviour is untested**, and it is the first thing to check. If it fails, the fallback is a pre-compiled generic grain, which was also tested and which removes the need for chaining altogether.

## Problem

A crumb needs two generators in sequence:

1. The Crumble generator reads `[Crumb]` methods and writes grain interfaces and grain classes.
2. The Orleans generator must read those grains and write their proxies and metadata.

Roslyn does not chain generators. Its cookbook states that "each generator will see the same input compilation, with no access to files created by other source generators", and that generators run unordered.

So when both generators run in one project, the build succeeds and the failure only appears at runtime. With the current generator in a single project there were no proxies, and the first call failed with:

```text
InvalidOperationException: Type "Spike.Crumbs.IChainedCrumbsFirstGrain" is not allowed.
```

The message is misleading, because the real cause is that Orleans never saw the interface.

Opting out is not an option either. `Microsoft.Orleans.CodeGenerator` arrives transitively through `Microsoft.Orleans.Core.Abstractions`, so any project referencing `Runtime.Orleans` runs the Orleans generator.

## Current State

The Playground compiles the crumbs twice:

| Project | Role |
|---|---|
| `Playground/Examples.Crumble` | Holds the crumbs and runs the Crumble generator. It writes generated files to `obj/Generated`. Used only as a build dependency. |
| `Playground/Examples` | Compiles `Examples.Crumble/src/*.cs` a second time and adds the generated files as ordinary source, so the Orleans generator sees them. This is the assembly the silo uses. |
| `Playground/Crumble` (`Examples.Full`) | Has both generators in one project. Compiles, but generated grains get no proxies. |

Keeping this working takes hand-written build logic in `Examples.csproj:28-43`: a wildcard include of another project's sources, an `IncludeCrumbleGeneratedFiles` target added after a clean build failed, and an `UpToDateCheckInput` added for the Visual Studio fast up-to-date check. A consumer of the published packages would have to copy all of it, while `docs/42for.net/crumble/introduction.md` promises one project and two package references.

Two more facts shape the solution:

- **The Orleans generator in 10.4.2 is incremental and public.** `OrleansSerializationSourceGenerator` is an `IIncrementalGenerator` that discovers grain interfaces through the syntax provider, so it picks up any source tree that is in the compilation before its phase runs.
- **The Crumble generator already reads most things from syntax.** It parses attributes from syntax nodes. The semantic model is used mainly to print fully qualified type names.

## What was tested

All variants were built in a scratch project outside the repository (`%TEMP%\crumble-spikes` on the machine where it was written), using the same sample crumbs, the real `Runtime.Orleans`, and Orleans 10.4.2 on SDK 10.0.403. Each one started a single local silo and called the crumbs through their executors: a crumb-to-crumb chain, an alias in a signature (`using Money = System.Decimal`), a `[GenerateSerializer]` model in the same project, and a synchronised crumb.

| Variant | Build | Proxies | Result at runtime |
|---|---|---|---|
| Both generators in one project (today's `Examples.Full`) | OK | 0 of 5 | **Fails** on the first call |
| A. Pre-compilation output | OK | 5 of 5 | **Works** |
| A, on the real Playground crumbs | OK | 17 of 17 | **Works** for the chain, synchronised, async and event crumbs called; the semantic phase resolved all 17 grain interfaces |
| A, on SDK 10.0.204 | Fails with `CS9057`, then `CS0246` | Not applicable | Clear build error |
| B. Pre-compiled generic grain | OK | 0 needed | **Works**, once the crumbs assembly is on the Orleans allow-list |
| C. One generator hosting both | OK without the compiler server | 5 of 5 | Works, but **fails under the compiler server** (see below) |
| E. `GenerateCodeForDeclaringAssembly`, two projects | Fails with `ORLEANS0110` when the crumbs project has a `[GenerateSerializer]` type | Not applicable | Not applicable |
| E, with the model moved to a third project | OK | 5 of 5 | **Works** |

Compile time for 500 crumbs in 50 classes, plus 300 unrelated classes:

| Setup | Compilations | Compiler time |
|---|---|---|
| Today (two projects) | 2 | 3.38 s (1.40 + 1.99) |
| A. Pre-compilation output | 1 | 1.95 s, of which the Orleans generator 0.52 s and the Crumble generator 0.03 s |
| B. Pre-compiled generic grain | 1 | 0.64 s |

These are medians of four runs on a warm compiler server on one Windows machine. The spike generators do not yet emit crumb keys or event registration, so treat the numbers as a rough comparison.

**Not tested:** Visual Studio, Rider, hot reload, Linux, the exact SDK 10.0.401 from `global.json`, a multi-silo cluster, and events.

## Options

| | A. Pre-compilation output | B. Generic grain | C. Hosting generators | D. Two-pass MSBuild | E. Orleans attribute | Today |
|---|---|---|---|---|---|---|
| Projects for crumbs | 1 | 1 | 1 | 1 | 2, or 3 with models | 2 |
| Compilations | 1 | 1 | 1 | 2 | 2 | 2 |
| One grain class per crumb | Yes | No | Yes | Yes | Yes | Yes |
| Semantic model while generating | No | Yes | Yes | Yes | Yes | Yes |
| Experimental API | Yes | No | No | No | No | No |
| Roslyn needed | 5.9 tested, 5.3 too old | 5.3 tested | Set by the Orleans generator | Any | Any | 5.3 |
| Must remove the Orleans generator from the build | No | No | Yes | No | No | No |
| Could help other host generators | Expected | No | Yes | Yes | No | No |
| Tested | Yes | Yes | Partly | No | Yes | Yes |

### A. Pre-compilation output (recommended)

`RegisterPreCompilationSourceOutput` runs before the compilation is finalised and adds its source to the compilation that every generator's standard phase sees. This is the one supported way for a generator's output to reach another generator. The design document names cross-generator visibility as a goal, though its main motivation was making Razor faster.

```mermaid
flowchart TB
    Files["Project .cs files<br/>also passed as AdditionalFiles"]

    subgraph pre["Pre-compilation phase: no compilation, syntax only"]
        Reader["Crumble: read crumbs from syntax"]
        Emit["Crumble: emit grains and executors"]
    end

    Comp["Compilation =<br/>your code + generated grains"]

    subgraph std["Standard phase: full semantic model"]
        Orl["Orleans generator:<br/>proxies, serializers, metadata"]
        Val["Crumble: validate, report diagnostics"]
    end

    Final["Final compilation and assembly"]

    Files --> Reader --> Emit --> Comp
    Comp --> Orl
    Comp --> Val
    Orl --> Final
    Comp --> Final
```

This keeps today's design: one named grain class per crumb, which shows up as its own row in the Orleans dashboard and can later carry per-crumb Orleans attributes. It also removes one compilation.

The price is that the phase accepts only inputs that do not depend on the compilation: additional files, parse options and analyzer config. Passing `CompilationProvider` or `SyntaxProvider` throws at runtime. So crumbs have to be found by parsing source text, which is covered in [Proposed Changes](#proposed-changes).

It is also the only tested option that keeps the door open for the planned hosts. Azure Functions and TickerQ both discover functions with their own generators, so Crumble will meet the same problem there. Emitting their attributes in this phase should work the same way, though that is an expectation and has not been tested. (Later, TickerQ turned out not to need it: its functions can be registered without its generator. See [architecture.md](architecture.md#in-one-process-tickerq).)

### B. Pre-compiled generic grain (fallback)

This removes the chain instead of solving it. The grains are written once in the runtime library, where Orleans processes them at the library's own compile time. The generator emits only a small definition class per crumb, which is used as a type argument:

```csharp
public interface ICrumbDefinition<TInput, TOutput>
{
    static abstract string Key { get; }
    static abstract Task<TOutput> Invoke(ICrumbExecutor executor, TInput input);
}

[StatelessWorker]
public sealed class StatelessCrumbGrain<TCrumb, TInput, TOutput>(ICrumbExecutorFactory factory)
    : Grain, IStatelessCrumbGrain<TCrumb, TInput, TOutput>
    where TCrumb : ICrumbDefinition<TInput, TOutput> { /* ... */ }
```

A call then looks like `GetGrain<IStatelessCrumbGrain<ChainedCrumbs_First_Crumb, Unit, string>>(contextKey)`.

This has real advantages: no experimental API, an older Roslyn, full semantic analysis, about three times faster to compile than A in this test, and a generator that is closer to independent of the host.

Its costs are why it is not the first choice:

- **No per-crumb Orleans attributes.** Placement, `[Reentrant]` and `[StatelessWorker(n)]` are read from the grain class, and all crumbs share the same few classes. Each setting that Crumble wants to expose would need its own variant.
- **Long grain types.** The tested identity was ``statelesscrumb`3[[Spike.Crumbs.ChainedCrumbs_First_Crumb,App],[_42.Crumble.Unit,GenericRuntime],[string]]/default``. Each crumb still gets its own grain type, but the dashboard and logs get harder to read, and renaming a class or assembly changes the identity.
- **Allow-list.** Orleans rejects these types until the assembly is allowed (`TypeManifestOptions.AddAllowedAssembly`). The generated `AddCrumbs()` can do it, but separate Orleans clients would have to call it too, and `Development` does not today.
- **More runtime change.** `ICrumbGrain`, `OrleansFlowClient` and the executors all change shape.
- **No help for other hosts.** Functions and TickerQ still need their generators to see generated methods.

### C. One generator hosting both (rejected)

A wrapper generator runs Crumble and then Orleans in nested `CSharpGeneratorDriver` instances and re-emits the combined output. It needs no syntax-only rewrite and it can chain anything, but it proved fragile:

- The compiler loads an analyzer's dependencies only if they are also passed as `/analyzer`, and every assembly passed that way has its generators run. So the hosted Orleans generator has to stay out of that list and be loaded by hand.
- A manual `AssemblyResolve` handler worked in some builds and failed in others with `CS8785` and `FileNotFoundException`. Builds with `UseSharedCompilation=false` always worked. The likely cause is that the compiler server shadow-copies analyzers, so the hosted assembly is not next to the wrapper, but this was not confirmed.
- When it failed and no user code referenced a generated type, the build still **succeeded**, with no grains and only a warning.
- It also needs a target that removes the real Orleans generator from `@(Analyzer)`, and it pins the Orleans generator version inside Crumble's package.

Embedding the assembly as a resource could fix the loading, but that adds more machinery to a design that is already the slowest of the working options: 7.8 s against 6.9 s for A with the compiler server off.

### D. Two-pass compilation in MSBuild (rejected, not tested)

A target calls the `Csc` task with only the Crumble generator, then adds the output to `@(Compile)` for the real compilation. This is the idea behind today's Playground, packaged so that one project is enough, and the Roslyn issue on generator ordering names two-phase compilation as the workaround that Blazor used in .NET 6.

It would work with any downstream generator and any Roslyn version. But it compiles everything twice, has to mirror a large part of `CoreCompile`, reports errors twice, and behaves differently in the IDE. With A available, that is a poor trade.

### E. `GenerateCodeForDeclaringAssembly` (useful interim step)

Orleans can generate code for types in a referenced assembly, through `[assembly: GenerateCodeForDeclaringAssembly(typeof(SomeCrumbClass))]`. The crumbs project keeps the Crumble generator, and a second project holds only that attribute.

This removes the shared sources and the custom target. But it still needs two projects, and `ORLEANS0110` forbids `[GenerateSerializer]` types in the crumbs assembly, so real applications would need a third. The Playground has no such types today, so this could replace its workaround right away if the main plan has to wait.

### Solutions that do not exist yet

The Roslyn team has no general ordering API. Issue [#57239](https://github.com/dotnet/roslyn/issues/57239) has been open since 2021, and the team's stated reason in 2024 was that nobody had found a viable design. Two related proposals are open: [#81395](https://github.com/dotnet/roslyn/issues/81395) (two-phase generators with a declaration phase that can use the compilation) and [#85239](https://github.com/dotnet/roslyn/issues/85239) (sharing values between generators). If #81395 ships, it could replace the syntax-only reader in A with a semantic one.

## Proposed Changes

These implement option A. The spike generator (`gens/PreComp` in the scratch project) is about 250 lines and is a usable starting point.

### 1. Raise the Roslyn pin

In `src/Crumble/SourceGenerator.Orleans/Directory.Packages.props`, change `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.Analyzers` from 5.3.0 to 5.9.0. Rewrite the comment there, and the matching line in `CLAUDE.md` about the generator staying on Roslyn 5.3. Among stable NuGet packages, 5.9.0 is the first with the API (5.6.0 does not have it). Suppress `RSEXPERIMENTAL007` only around the two registration calls, with a comment linking to [#83089](https://github.com/dotnet/roslyn/issues/83089).

### 2. Pass the sources to the generator

Add `src/Crumble/SourceGenerator.Orleans/src/build/42.Crumble.SourceGenerator.Orleans.targets`, packed under `build/`:

```xml
<Project>
  <Target Name="CrumbleCollectSources" BeforeTargets="GenerateMSBuildEditorConfigFileShouldRun;CoreCompile">
    <ItemGroup>
      <AdditionalFiles Include="@(Compile)" Condition="'%(Compile.Extension)' == '.cs'" Visible="false" />
    </ItemGroup>
  </Target>
</Project>
```

It is a target rather than a static item so that it also catches `Compile` items added by other targets. Package consumers get it automatically. Projects in this repository that use a `ProjectReference` to the generator need an explicit `<Import>`.

### 3. Split the generator into four parts

`GrainSourceGenerator` (830 lines) becomes:

| Part | Responsibility | Depends on the compilation |
|---|---|---|
| `CrumbSyntaxReader` | One additional file to one equatable `CrumbFileModel` | No |
| `CrumbFileEmitter` | One model to one generated file | No |
| `CrumbAssemblyEmitter` | All models to keys, registrations and `AddCrumbs()` | No |
| `CrumbValidator` | Checks the crumbs semantically and reports diagnostics | Yes |

```csharp
public void Initialize(IncrementalGeneratorInitializationContext context)
{
    var files = context.AdditionalTextsProvider
        .Where(static text => text.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        .Combine(context.ParseOptionsProvider)
        .Select(static (input, token) => CrumbSyntaxReader.Read(input.Left, (CSharpParseOptions)input.Right, token))
        .Where(static model => model is not null)
        .Select(static (model, _) => model!);

#pragma warning disable RSEXPERIMENTAL007 // https://github.com/dotnet/roslyn/issues/83089
    context.RegisterPreCompilationSourceOutput(files, CrumbFileEmitter.Emit);
    context.RegisterPreCompilationSourceOutput(files.Collect(), CrumbAssemblyEmitter.Emit);
#pragma warning restore RSEXPERIMENTAL007

    var declared = context.SyntaxProvider.ForAttributeWithMetadataName(
        "_42.Crumble.CrumbAttribute",
        static (node, _) => node is MethodDeclarationSyntax,
        CrumbValidator.ReadDeclaration);

    context.RegisterSourceOutput(declared.Collect().Combine(context.CompilationProvider), CrumbValidator.Report);
}
```

Models hold strings and equatable arrays, never symbols or syntax. The generated header drops the timestamp, so output is reproducible. Outputs are initialised with `default!`, which removes the nullable warnings generated grains cause today.

### 4. Read crumbs from syntax

The reader returns early when a file's text does not contain `Crumb`, so most files are never parsed. It parses the rest with the project's own parse options, so `#if` symbols apply.

| Needed | Today, from symbols | New, from syntax |
|---|---|---|
| Names of method, class, namespace | Symbol | Identifiers and enclosing declarations |
| Input and output types | Fully qualified display string | The type as written, resolved by copying the file's `using` directives into the generated file |
| Is the attribute a crumb | Name contains `Crumb` | Simple name is exactly `Crumb` or `CrumbAttribute`, possibly qualified |
| Void, `Task`, `ValueTask` | Symbol name | Return type syntax, possibly qualified |
| Static | Symbol | Modifiers |
| Type nested in the crumb class | Fully qualified | Rewritten to `Class.Type`, because it would not resolve outside the class |

The last row matters in practice: `Orchestrator.InputData` in the Playground needs it, and the spike handles it.

Some things cannot be seen from syntax. The validator turns each into a clear error instead of leaving a confusing failure:

| Case | Handling |
|---|---|
| The attribute reached through an alias (`using C = ...CrumbAttribute`) | Validator finds a crumb with no grain and reports "not discovered" |
| Another attribute that happens to be called `Crumb` | Validator finds a grain with no real crumb and reports it |
| A crumb in a file that is not an additional file, or was produced by another generator | "Not discovered", suggesting the missing targets file |
| A type nested in a base class | Build error in generated code, with a validator message telling the user to qualify the type |
| A non-literal `Key` or event argument | Reported as unsupported (only literals work today too) |
| A different type named `Task` | Reported by the validator |

### 5. Lay out the output per source file

| Output | File | Reason |
|---|---|---|
| Grains, plus partial executor members | One per source file, named with a hash of its path | It needs exactly that file's `using` directives. A class split over two files is handled naturally. |
| The executor's constructor and context key | One per class | It must exist once per class and uses no user types |
| Keys, registrations, `AddCrumbs()` | One per assembly | Uses fully qualified names, which also fixes the multi-namespace errors |

Names use the namespace, so classes with the same name in two namespaces no longer collide.

### 6. Add diagnostics

`RegisterPreCompilationSourceOutput` cannot report diagnostics, so all of them come from `CrumbValidator`, with the full semantic model available:

| Id | Severity | Meaning |
|---|---|---|
| `CRUMB0001` | Error | A `[Crumb]` method was not discovered in the pre-compilation phase |
| `CRUMB0002` | Error | A discovered "crumb" does not use `_42.Crumble.CrumbAttribute` |
| `CRUMB0003` | Error | Unsupported method: generic, static, or more than one parameter (pending the decisions in [planning.md](planning.md)) |
| `CRUMB0004` | Error | Unsupported class: generic, not public, or a nested class |
| `CRUMB0005` | Error | Duplicate crumb key, including overloads that need an explicit `Key` |
| `CRUMB0006` | Error | An event does not match the signature, e.g. `[TimeEvent]` with no parameter |
| `CRUMB0007` | Warning | An input or output type has no Orleans serializer. Today this is `CodecNotFoundException` at runtime |
| `CRUMB0008` | Error | A non-literal `Key` or event argument |

`CRUMB0009` to `CRUMB0012` came later, see the [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md).

### 7. Define crumb keys without type names

Today's default key hashes the fully qualified parameter types. The reader sees types only as written, so renaming `string` to `String` would change the key. Reflection also computes a different key today, which is why `IFlowClient` delegates fail.

The new default keeps the form `Class.Method.<hash>`, but hashes `Namespace.Class.Method~genericArity/parameterCount`, a string that both syntax and `MethodInfo` produce identically. Overloads with the same number of parameters would collide, which `CRUMB0005` reports. **Default keys change once**, which is acceptable before 1.0. If the delegate overloads are removed instead (see [planning.md](planning.md)), the same formula still gives stable keys.

### 8. Simplify the Playground

1. Move the crumbs from `Examples.Crumble/src` to `Examples/src`, along with `TimeBasedCrumbs.cs` from `Playground/Crumble`.
2. Reduce `Examples.csproj` to `Microsoft.Orleans.Sdk`, `Runtime.Orleans`, the generator reference and the `<Import>`. Remove the shared `Compile` include, `UpToDateCheckInput` and `IncludeCrumbleGeneratedFiles`.
3. Delete `Playground/Examples.Crumble` and `Playground/Crumble`, and remove both from `42.mono.slnx`.

### 9. Add tests

| Project | Covers |
|---|---|
| `src/Crumble/SourceGenerator.Orleans/test` | Runs the Crumble and Orleans generators together in a `CSharpGeneratorDriver`, and asserts that a proxy exists for each grain. Runs each input from the generator table in [planning.md](planning.md). Checks with tracked steps that editing an unrelated file reuses cached outputs. Checks `#if`, aliases, nested types and partial classes. |
| `src/Crumble/Runtime.Orleans/testint` | Runs crumbs on an in-process cluster with `Microsoft.Orleans.TestingHost` (new central package entry, in alphabetical order). |

Both follow the xUnit v3 and Microsoft.Testing.Platform rules in `CLAUDE.md`, and are added to `42.mono.slnx`.

### 10. Update the documentation

Update `docs/42for.net/crumble/introduction.md` with the minimum SDK, `docs/Crumble/architecture.md` with the new build flow, and the Crumble section of `CLAUDE.md`. Per the Documentation Workflow, implementing this adds a review under `docs/Crumble/specs/reviews/`.

## Delivery

### Phase 0: check the gates

Use the spike. It should take hours rather than days, and it decides between A and B.

| Gate | Pass condition |
|---|---|
| Visual Studio with Roslyn 5.9 | `IChainedCrumbsExecutor` resolves in the editor. An **unsaved** change to a crumb's signature updates the executor. A file in both `Compile` and `AdditionalFiles` causes no duplicates or errors. |
| Rider | The same checks |
| `dotnet watch` | A change to a crumb's body applies, or restarts cleanly |
| SDK 10.0.401 and Linux | The spike builds and runs, for the `global.json` minimum and for CI |
| Multi-silo | Crumbs run across the three Aspire replicas |

If the Visual Studio gate fails, switch to B. If only Rider fails, the decision depends on which IDE matters more, and whether a command-line build is an acceptable workaround until it is fixed.

### Phase 1: rewrite the generator

Sections 1 to 7 and 9. **Done when** the generator tests pass for every input in the planning table, and a project with both generators runs its crumbs in the cluster test.

### Phase 2: simplify the Playground

Section 8. **Done when** a clean `dotnet build src` succeeds, `GET /dev` works under Aspire, and `Examples.csproj` has no custom targets.

### Phase 3: package

Packaging and section 10. **Done when** a new project outside the repository, using only the two NuGet packages, runs a crumb on Orleans.

## Risks

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| The experimental API changes or goes away | Low: approved in API review, and Razor depends on it | High | The reader and emitters do not depend on how they are registered. B is tested as a fallback. A small change only touches `Initialize`. |
| Files in both `Compile` and `AdditionalFiles` misbehave in an IDE | Unknown | High | Phase 0 gate. `.razor` files have long travelled through `AdditionalFiles`, but `.cs` files listed twice are unusual. |
| Types as written do not resolve in generated code | Medium for unusual code | Low: a build error | Copied usings, nested type rewriting, validator messages, and a test for each case. |
| Consumers on an older SDK | Certain for some | Medium: `CS9057` then `CS0246` | State the minimum SDK in the docs. The `CS9057` warning names the cause. |
| Roslyn's pre-compilation trees add cost in the IDE | Low | Low | Per-file caching and the text pre-filter. Measured at 0.03 s for 500 crumbs on the command line. |
| Other analyzers scan every additional file | Low | Low | `Visible="false"` hides them. Measure if a project reports slowdowns. |

## Sources

- Roslyn: [incremental generators cookbook](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.cookbook.md), [pre-compilation source outputs design](https://github.com/dotnet/roslyn/blob/main/docs/features/pre-compilation-source-outputs.md), [API proposal #83089](https://github.com/dotnet/roslyn/issues/83089), [generator ordering #57239](https://github.com/dotnet/roslyn/issues/57239), [`RazorSourceGenerator`](https://github.com/dotnet/roslyn/blob/main/src/Razor/src/Compiler/Microsoft.CodeAnalysis.Razor.Compiler/src/SourceGenerators/RazorSourceGenerator.cs)
- Orleans: [generator source at the 10.4.2 commit](https://github.com/dotnet/orleans/blob/876ffe0338e41bc6339e85ee5696dbee6cf9a4c4/src/Orleans.CodeGenerator/OrleansSourceGenerator.cs), [`GenerateCodeForDeclaringAssemblyAttribute`](https://learn.microsoft.com/dotnet/api/orleans.generatecodefordeclaringassemblyattribute)
- Other hosts: [Azure Functions `FunctionMetadataProviderGenerator`](https://github.com/Azure/azure-functions-dotnet-worker/blob/6647c454b1820711125a2639b0a3fee47dffc088/sdk/Sdk.Generators/FunctionMetadataProviderGenerator/FunctionMetadataProviderGenerator.cs), [TickerQ package](https://www.nuget.org/packages/TickerQ)
