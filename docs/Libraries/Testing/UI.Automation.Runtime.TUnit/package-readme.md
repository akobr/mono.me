# 42.Testing.UI.Automation.Runtime.TUnit

The **TUnit** adapter of the 42 UI automation framework (Playwright, BrowserStack, Testiny). It references `TUnit.Core`; the test project references `TUnit` (engine and entry point) and runs with `dotnet run`.

- `UiTest`: the base class of a UI test, with `Page`, `Context`, the leased `User`, `Settings`, seeded `Data`, `RequiredUser`, `SignedIn`, `CleanUpAsync` and `LeaseAnotherUserAsync`; its artifacts are attached to TUnit's HTML and TRX reports.
- `AutomationTest`: the base class of a test without a page (e.g. one that runs a command line), with everything of `UiTest` except `Page`, `Context` and `SignedIn`; it starts no browser, and `OpenBrowserAsync` opens a context only when the test asks for one (`UiTest` derives from it).
- The input and output models: `Placeholders` (the scope's `PlaceholderMap`), `Fill(record)` and `Fill(text)`, which fill a declared model or a text with the values of its placeholders, `Observe(name, value)` and `ObserveAsync(name, locator)`, which add what the product answered to the attempt's `output.json`. The adapter ends the steps before `CleanUpAsync`, so the last observations show what the test left.
- Secrets in a failure: an exception of the start, the body or the clean-up whose text holds a secret of the scope (the settings' secrets, the pool users' e-mails, the values of `Scope.AddSecret`, of these also a part of 12 characters or more) reaches TUnit as one that shows `***` in its place; the outcome, the retry and the reports of the run follow the exception that was thrown (`TestOutcomeMapper.Unwrap`). An exception without a secret goes on as it is, and so does everything else that TUnit shows (a hook of a derived class, the console, a test's arguments and name).
- The session hooks run from the library: settings before discovery (`Execution:MaxParallelTests` goes to TUnit, and TUnit's hook timeout is raised to the settings' start budget, so a slow lease or BrowserStack connection ends Blocked with its own message), the session (and the setup's target check) before the first test, the reporters' completion after the last. Before the first test the hooks also build the plan of the run from TUnit's selected tests and have `plan.json` written, also without a target; when every selected test is skipped by an attribute, the hook after the last test writes it. The `ui-automation:` log shows the settings' secrets as `***`.
- `SharedFixture`: the base class of a setup that tests share by a key and only read, taken through a property, `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")] public required T … { get; init; }`. TUnit sets it up once per key and run; its `SetUpAsync` runs as a leased user in a scope of its own, and a failure fails every test that reads it, without a retry. `SharedFixtureRules.Check` finds a fixture taken through a constructor or without its key, as a test without a target.
- Attributes: `[Elementary]`, `[Area("…")]`, `[Serial]`, `[RequiresProvider]`, `[RequiresEngine]`, and for the assembly `[UiAutomationSetup<T>]`, `[ReportResults]`, `[ConfiguredRetry]` (retries per `Execution:Retries`) and `[BrowserStackSessionLimit]`.
- `JsonModels`: the variants of a test from the JSON models of its class (`<Class>.json` next to `<Class>.cs`, embedded) as TUnit's `TestDataRow<T>`, one per variant, for `[MethodDataSource]`. A row is named `<Method>(<$name>)`, its categories are `$labels` and its skip reason `$skip`. `Read` checks the whole file and every model first, so a problem fails the method with every problem in its message.
- A variant's identity (`TestIdentityFactory`): its id is `<assembly>/<class>/<method>/<method>(<$name>)`, without the positional hash of the method's rows, so its seeds, artifacts and reports stay when the file is reordered. Its `$case` is its only case link, in place of the method's and the class's `[TestCase]`, and its `$name` is its `Variant`, which names its recording sets and is in the plan of the run.

```csharp
[assembly: UiAutomationSetup<ShopAutomationSetup>]
[assembly: ReportResults]
[assembly: ConfiguredRetry]
[assembly: BrowserStackSessionLimit]

[Area("Checkout")]
public sealed class CheckoutTests : UiTest
{
    [Test]
    [Elementary]
    public async Task Cart_ShowsTheItem()
    {
        await Page.GotoAsync("cart");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Cart" })).ToBeVisibleAsync();
    }

    // The variants of Checkout_PaysWith in CheckoutTests.json: { "Checkout_PaysWith": [ { "$name": "card", "$case": 12, "method": "card" }, … ] }
    public static IEnumerable<TestDataRow<PaymentModel>> Payments()
        => JsonModels.Read<PaymentModel>(typeof(CheckoutTests), nameof(Checkout_PaysWith));

    [Test]
    [MethodDataSource(nameof(Payments))]
    public async Task Checkout_PaysWith(PaymentModel model)
    {
        await Page.GotoAsync($"checkout?method={model.Method}");
    }
}

public sealed record PaymentModel(string Method);
```

```bash
dotnet run --project src/Shop/UI.AutomationTests -- --treenode-filter "/**[Category=Elementary]"
```

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), with the recipe to adopt it in a project.
