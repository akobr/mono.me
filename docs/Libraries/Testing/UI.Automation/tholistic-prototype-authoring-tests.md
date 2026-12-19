# tHolistic prototype: writing tests

This page shows how tests are written for the prototype, with the examples of `src/tHolistic/tHolistic.Examples`. Each section says what works today. Concept ids (`C01`…) refer to [tholistic-prototype-concepts.md](tholistic-prototype-concepts.md); defect ids (`D01`…) refer to [tholistic-prototype-status.md](tholistic-prototype-status.md).

> **Note:** The prototype is not ready for a real suite: no result reaches `dotnet test` or Test Explorer (D01). This page documents its authoring model, which [tholistic-plan.md](tholistic-plan.md) proposes to carry over to TUnit.

## The test project

A test project references the engine and the VSTest adapter, plus `Microsoft.NET.Test.Sdk`, and embeds each test class's JSON models next to the class (C11):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <EmbeddedResource Include="ExampleOfMethodTests.json">
      <DependentUpon>ExampleOfMethodTests.cs</DependentUpon>
    </EmbeddedResource>
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\tHolistic\src\tHolistic.csproj" />
    <ProjectReference Include="..\..\tHolistic.Runner.VisualStudio\src\tHolistic.Runner.VisualStudio.csproj" />
  </ItemGroup>
</Project>
```

VSTest finds the adapter because its assembly name ends with `.TestAdapter`. `dotnet test` must run in VSTest mode, which is the branch's default. Discovery only looks at assemblies that reference `42.tHolistic.Abstractions`.

## A test without data

```csharp
public class ExampleOfMethodTests(ExampleTestSteps steps)
{
    [Test]
    public void Test4()
    {
        Debug.WriteLine("Test4 with zero parameters.");
    }
}
```

The class has exactly one public constructor, and every test case gets a new instance of it. The method may return `void`, `Task` or `ValueTask`, and it fails by throwing an exception. The id is `{Type}.{Method}`.

**Today:** works (C01).

## A data-driven test

A parameter with no attribute, or with `[FromModel]`, takes its value from the model. A method with such a parameter gets one test case per model in the class's JSON:

```json
{
  "Test1": [
    { "Text": "First test", "Number": 1 },
    { "$name": "Second", "Text": "Second test", "Number": 2 }
  ],
  "Test3": [ "First test", "Second test", "Third test" ],
  "Test7": { "Text": "Test 7", "Number": 7 }
}
```

```csharp
[Test]
public void Test3(string input) => Debug.WriteLine($"Test3: {input}");
```

| JSON | Test cases |
|---|---|
| An array | One per item: `Test3(model: Models[0])` to `Test3(model: Models[2])` |
| An object | One: `Test7(model: Model)` |
| An item with `$name` | Named by it: `Test1(model: Second)` |

Give every model a `$name`. The id of a model without one comes from its position in the array, and changes when the items are reordered (C04). A class with a single test method may put its models at the root of the file. A method that needs a model but has none is not discovered, and discovery logs an error.

**Today:** works (C11, C12). `$labels`, `$priority` and `$dependencies` are ignored (C13).

## Slicing the model for the steps

Declare the model as an interface that combines one interface per step. Each step then takes only the slice it reads or writes (C15):

```csharp
public interface IExampleFirstStepModel { string Text { get; set; } }
public interface IExampleSecondStepModel { int Number { get; set; } }
public interface IExampleModel : IExampleFirstStepModel, IExampleSecondStepModel { }

[Steps]
public class ExampleTestSteps
{
    [Step]
    public Task FirstStep(IExampleFirstStepModel model) { /* uses model.Text */ return Task.CompletedTask; }

    [Step]
    public Task SecondStep(IExampleSecondStepModel model) { /* uses model.Number */ return Task.Delay(10000); }
}

public class ExampleOfMethodTests(ExampleTestSteps steps)
{
    [Test]
    public async Task Test1(IExampleModel model)
    {
        await steps.FirstStep(model);
        await steps.SecondStep(model);
    }
}
```

The engine fills an interface proxy from the JSON. A step may also write into its slice, so a later step can read the value. That is the living model (C16) of `DepositToNewAccount`.

**Today:** works (P16). `DepositToNewAccount` itself is not discovered, because its models are a static C# field.

## Picking a value with JSONPath

```csharp
[Test]
public void Test2([FromModel(JQuery = "$.Number")] int number) { ... }
```

With the model `{ "$name": "Named", "Text": "Named test", "Number": 10 }`, `number` is `10`.

**Today:** works for values and strings. On an interface parameter, the path is ignored (D16).

## Injecting services, fixtures and models

| Attribute | Source |
|---|---|
| `[FromContainer]` | A service of the host's container; `ServiceType` asks for a subtype of the parameter's type, `ServiceName` for a keyed service |
| `[FromModel]` | The model, or its token at `JQuery` |
| `[FromFixture]` | The fixture of `Label`, or a fixture of the parameter's type among the test's labels |
| none | Tried in turn: a value from the model, a service, a fixture, an interface model, then the type activated recursively |

```csharp
[Test(Labels = ["CustomFixture"])]
public void Test7(
    [FromContainer] IExampleService service,
    [FromFixture] ExampleLabelFixture fixture,
    IExampleModel model)
{
}
```

The same rules apply to constructor parameters. The resolution is drawn in [tholistic-prototype-architecture.md](tholistic-prototype-architecture.md#activation).

**Today:** models, fixtures and the engine's own services resolve. A test project cannot register its own services, so `Test5` and `Test7` fail (D13). The scope created for each test is not used (D12).

## Fixtures

A fixture is a class that implements `IFixture` or `IFixture<T>`. Its label decides which tests share it (C20):

```csharp
[Label("CustomFixture")]
public class ExampleLabelFixture : IFixture<ExampleLabelFixture>, IAsyncLifetime
{
    public ValueTask InitializeAsync() => ...;
    public ValueTask DisposeAsync() => ...;
}
```

| Label | Shared by |
|---|---|
| `[Label("CustomFixture")]` | Every test labelled `CustomFixture` |
| `[Label("MyApp.Billing")]`, a namespace | Every test in that namespace and below |
| The full name of a test class | The method tests of that class |

**Today:** a test receives a fixture, but a new instance each time, and `InitializeAsync` and `DisposeAsync` are never called (D10, D11).

## Step libraries

Put the steps of a domain into a class marked `[Steps]`, and inject it into the test classes that use them. The engine wraps a call of a `[Step]` method in a step scope of `ITestRunContext` (C09, C10).

**Today:** only `public virtual` step methods are intercepted, and only when they are called from outside the class. An async step's scope closes when its task is returned, not when the task completes. The default context writes only `Debug` lines (D15).

## Class scenarios

```csharp
[Test(
    ExternalId = "42.2057",
    Priority = 100,
    Labels = [Labels.Automation, "feature1", "app1", "subscriptionKey", "CustomFixture"])]
public class ExampleClassTest(
    [FromModel] IExampleModel model,
    [FromFixture] ExampleLabelFixture customFixture,
    [FromContainer] ITestRunContext context)
{
    public void Send_2() { }
    public void Validate3() { }
    public void _1Fill() { }
}
```

The public methods are the steps, ordered by `[Order]`, a leading `_N` or trailing digits (C03): `_1Fill`, `Send_2`, `Validate3`. The class gets one test case per model in `ExampleClassTest.json`.

**Today:** discovered, but never executed: every case fails (D09).

## Relations between tests

| Relation | Example | Today |
|---|---|---|
| Dependency | `[Test(Dependencies = ["MyApp.Accounts.CreateAccount"])]` | Broken: tests lost, run twice, hangs, wrong order, and no skip after a failure (C27) |
| Run alone | `[Test(NonParallelizable = true)]` | Works, unless another test depends on it (C29) |
| Mutual exclusion | `[Test(Labels = ["db"], NonParallelizableWith = ["db"])]` | Crashes the plan (C30) |
| Keyed lock | `[Synchronized("db")]` | Runs the test twice (C31) |

Dependencies and exclusions name a label or a test's fully qualified name (C25). A name that matches nothing is ignored without a warning.

## Labels

```csharp
[Test(Labels = [Labels.Smoke, Labels.Regression, "billing"])]
```

Besides its own labels, every test gets the segments and dot prefixes of its namespace and type as labels (C24). `Labels` defines 28 names of testing types (C23). Labels become VSTest traits (`Label=Smoke`).

**Today:** works, with duplicate traits and a case-sensitive lookup (D25).

## Summary of today's state

| Feature | Usable today |
|---|---|
| Method tests, with or without models | Yes, but no result reaches `dotnet test` |
| JSON models, `$name`, JSONPath, interface slices | Yes |
| Services of the test project | No |
| Shared fixtures and their lifetime | No |
| Step interception and reporting | Virtual steps only; `Debug` output only |
| Class scenarios | No |
| Dependencies, exclusions, keyed locks | No |
| Run-alone tests | Yes |
| Labels | Yes |
| Running selected tests from Test Explorer | No: their models are dropped |
