using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Bindings and Resolved: binding expressions ("@…") in a configuration. The Resolved tab shows the document the server
// evaluated, covered until Reveal, or the error of a binding it cannot evaluate; the JSON editor completes and explains
// @config, and a form field becomes a binding with fx. The bindings use only the function config, which every target
// registers (the mock and a deployed server); the rest of a server's catalog differs.
[Area(Area.Configurations)]
public sealed partial class ConfigurationBindingTests : PlatformTest
{
    // The model of Configurations_Resolved_RevealShowsEvaluatedBindings (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationModel>> EvaluatedBindings()
        => JsonModels.Read<ConfigurationModel>(typeof(ConfigurationBindingTests), nameof(Configurations_Resolved_RevealShowsEvaluatedBindings));

    // The model of Configurations_Resolved_ShowsBindingError (JsonModels).
    public static IEnumerable<TestDataRow<BindingErrorModel>> BindingErrors()
        => JsonModels.Read<BindingErrorModel>(typeof(ConfigurationBindingTests), nameof(Configurations_Resolved_ShowsBindingError));

    // The model of Configurations_JsonEditor_CompletesAndExplainsBindings (JsonModels).
    public static IEnumerable<TestDataRow<BindingCompletionModel>> Completions()
        => JsonModels.Read<BindingCompletionModel>(typeof(ConfigurationBindingTests), nameof(Configurations_JsonEditor_CompletesAndExplainsBindings));

    // The model of Configurations_FormBinding_UseAndConvertToValue (JsonModels).
    public static IEnumerable<TestDataRow<BindingFormModel>> FormBindings()
        => JsonModels.Read<BindingFormModel>(typeof(ConfigurationBindingTests), nameof(Configurations_FormBinding_UseAndConvertToValue));

    // CFG-BND-01: Resolved is hidden until Reveal and shows the evaluated bindings.
    // A url bound to the document's own base: Resolved warns that it may contain secrets and covers the document (out
    // of the accessibility tree) until Reveal, which shows the url evaluated; Effective keeps the binding as written,
    // and another visit of Resolved covers the document again. The document comes from the JSON model
    // (ConfigurationBindingTests.json).
    [Test]
    [MethodDataSource(nameof(EvaluatedBindings))]
    [TestCase(214)]
    [UserRole(Role.Editor)]
    public async Task Configurations_Resolved_RevealShowsEvaluatedBindings(ConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var origin = model.Document["base"]!.GetValue<string>();
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Document));
        await MovePointerOffBindingsAsync();

        await Step(1, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        var resolved = configuration.ResolvedView;
        await resolved.WaitForResolvedAsync();
        await Expect(resolved.SecretsAlertTitle).ToBeVisibleAsync();
        await ExpectCoveredAsync(resolved);

        await Step(2, "Click \"Reveal\"");
        var document = await resolved.RevealAsync();
        await Expect(document.Content).ToContainTextAsync($"\"url\": \"{origin}\"");

        await Step(3, "Click the tab \"Effective\"");
        await configuration.OpenTabAsync("Effective");

        // The Effective tab shows the binding as written: a JSON string with escaped quotes.
        await Expect(configuration.EffectiveView.Document.Content).ToContainTextAsync(ConfigurationText.Member(model.Document, "url"));
        await Expect(configuration.EffectiveView.Document.Content).Not.ToContainTextAsync($"\"url\": \"{origin}\"");

        await Step(4, "Click the tab \"Resolved\" again");
        await configuration.OpenTabAsync("Resolved");
        await resolved.WaitForResolvedAsync();
        await ExpectCoveredAsync(resolved);
    }

    // CFG-BND-02: A binding that cannot be evaluated shows the binding error.
    // The server refuses a binding it cannot evaluate (422): Resolved shows the error with the server's message instead
    // of the document. The mock refuses a @config of a missing path; a deployed server resolves that to null and
    // refuses it only inside an interpolation, so the binding follows the target. Once the value is plain again (v3),
    // Resolved offers Reveal. The documents come from the JSON model (ConfigurationBindingTests.json).
    [Test]
    [MethodDataSource(nameof(BindingErrors))]
    [TestCase(221)]
    [UserRole(Role.Editor)]
    public async Task Configurations_Resolved_ShowsBindingError(BindingErrorModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var broken = Target.IsMock ? model.BrokenOnMock : model.BrokenOnServer;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(broken));
        await MovePointerOffBindingsAsync();

        await Step(1, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        var resolved = configuration.ResolvedView;
        await resolved.WaitForResolvedAsync();
        await Expect(resolved.SecretsAlertTitle).ToBeVisibleAsync();
        await Expect(resolved.BindingError).ToBeVisibleAsync();
        if (Target.IsMock)
        {
            await Because("the server's message names the binding that it refused");
            await Expect(resolved.BindingErrorDescription).ToContainTextAsync(broken.Single().Value!.GetValue<string>());
        }
        else
        {
            // A deployed server words its message itself and does not name the binding.
            await Expect(resolved.BindingErrorDescription).Not.ToBeEmptyAsync();
        }

        await Step(2, "Look for the resolved document");
        await Expect(resolved.RevealButton).ToHaveCountAsync(0);
        await Expect(resolved.CoveredDocument).ToHaveCountAsync(0);

        await Step(3, "Replace the document on \"Edit\" and save");
        await configuration.OpenEditTabAsync(model.Annotation);
        await configuration.SetDocumentAsync(ConfigurationText.OneLine(model.Fixed));
        await configuration.SaveAsync(3);

        await Step(4, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        await resolved.WaitForResolvedAsync();
        await Expect(resolved.RevealButton).ToBeVisibleAsync();
        await Expect(resolved.BindingError).ToHaveCountAsync(0);
    }

    // CFG-BND-03: The JSON editor completes @config paths, explains them on hover, and Bindings filters the reference.
    // "@con" in a string value offers config, whose argument lists the paths of the draft ({"count": 1} before the
    // partial text): picking /count writes the escaped binding. Hovering it explains the function; the toolbar's
    // Bindings reference (not insertable, so without Use) filters to config's entry, or to nothing. The document, the
    // typed texts and the filters come from the JSON model (ConfigurationBindingTests.json).
    [Test]
    [MethodDataSource(nameof(Completions))]
    [TestCase(224)]
    [UserRole(Role.Editor)]
    public async Task Configurations_JsonEditor_CompletesAndExplainsBindings(BindingCompletionModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);

        // The one path of the document, which the completion of the binding offers.
        var path = $"/{model.Document.Single().Key}";
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();

        var editor = configuration.Document;
        await Step(1, "Insert a document, then start an \"endpoint\" value");
        await configuration.SetDocumentAsync(ConfigurationText.OneLine(model.Document));
        await editor.ReplaceAsync($"{{\n  \"{model.Property}\": \"");
        await Expect(configuration.SaveButton).ToBeDisabledAsync();

        // Typed, not inserted: only key presses open the completion.
        await Step(2, "Type @con and pick the completion \"config\"");
        await editor.TypeAsync(model.Typed);
        await editor.BindingCompletionStartingWith("config").ClickAsync();
        await Expect(editor.BindingCompletion(path)).ToBeVisibleAsync();

        await Step(3, "Click \"/count\" and close the document");
        await editor.BindingCompletion(path).ClickAsync();
        await App.Page.Keyboard.PressAsync("End");
        await App.Page.Keyboard.InsertTextAsync("\"\n}");
        await Expect(editor.Content).ToContainTextAsync($"\"{model.Property}\": \"@config(\\\"{path}\\\")\"");

        await Step(4, "Hover the binding");
        await editor.HoverBindingAsync("Function config");
        await Expect(editor.BindingHoverCard).ToContainTextAsync("Reads a value of the configuration being resolved");
        await MovePointerOffBindingsAsync();

        var reference = configuration.BindingReference;
        await Step(5, "Click \"Bindings\" and filter by config");
        await configuration.BindingsButton.ClickAsync();
        await Expect(reference.Region).ToBeVisibleAsync();
        await reference.FilterAsync(model.Filter);
        await Expect(reference.Entry("function-config")).ToBeVisibleAsync();
        await Expect(reference.UseButtons).ToHaveCountAsync(0);

        await Step(6, "Filter by zzzz-nomatch");
        await reference.FilterAsync(model.NoMatch);
        await Expect(reference.NothingMatches(model.NoMatch)).ToBeVisibleAsync();
        await Expect(reference.Entry("function-config")).ToHaveCountAsync(0);
    }

    // CFG-BND-04: fx turns a form field into a binding, Use fills it, and Convert to value turns it back.
    // In Form mode (the annotation's schema has a plain string, so the binding passes the server's schema check) fx
    // makes the field a monospace binding "@"; the field's reference lists every section, and Use puts config's first
    // example in (the mock's and the server's differ, so only its start is checked). The binding saves as v2, JSON
    // shows it, and Convert to value leaves the text without "@", one change. The schema comes from the JSON model
    // (ConfigurationBindingTests.json).
    [Test]
    [MethodDataSource(nameof(FormBindings))]
    [TestCase(227)]
    [UserRole(Role.Editor)]
    public async Task Configurations_FormBinding_UseAndConvertToValue(BindingFormModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);
        await ConfigurationSteps.CreateAnnotationSchemaAsync(App, Routes, model.Annotation, model.Schema.ToJsonString());

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the configuration and click \"fx\" in \"Endpoint\"");
        await configuration.OpenAsync(model.Annotation);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.FormMode).ToBeCheckedAsync();

        var form = configuration.Form;
        var endpoint = form.TextInput("/endpoint");
        await form.FxButton("/endpoint").ClickAsync();
        await Expect(endpoint).ToHaveValueAsync("@");
        await Expect(endpoint).ToHaveCSSAsync("font-family", Monospace());
        await Expect(form.BindingNote("/endpoint")).ToBeVisibleAsync();
        await Expect(form.ConvertToValueButton("/endpoint")).ToBeVisibleAsync();

        var reference = configuration.BindingReference;
        await Step(2, "Click \"Binding reference\"");
        await form.BindingReferenceButton("/endpoint").ClickAsync();
        await Expect(reference.Region).ToBeVisibleAsync();
        foreach (var section in new[] { "Expressions", "Functions", "Sources", "Object bindings" })
        {
            await Expect(reference.SectionHeading(section)).ToBeVisibleAsync();
        }

        await Step(3, "Click \"Use\" on the function config");
        await reference.Entry("function-config").GetByRole(AriaRole.Button, new() { Name = "Use", Exact = true }).First.ClickAsync();
        await Expect(reference.Region).ToBeHiddenAsync();
        await Expect(endpoint).ToHaveValueAsync(ConfigBinding());
        await Expect(form.BindingExplanation("/endpoint")).ToContainTextAsync("Function config: Reads a value of the configuration being resolved");

        await Step(4, "Press Ctrl/Cmd+S");
        await configuration.SaveWithShortcutAsync(endpoint, 2);

        await Step(5, "Click \"JSON\"");
        await configuration.JsonMode.ClickAsync();
        await Expect(configuration.Editor).ToContainTextAsync("\"endpoint\": \"@config(");

        await Step(6, "Click \"Form\", then \"Convert to value\"");
        await configuration.FormMode.ClickAsync();
        await form.ConvertToValueButton("/endpoint").ClickAsync();
        await Expect(endpoint).ToHaveValueAsync(ConfigValue());
        await Expect(endpoint).Not.ToHaveCSSAsync("font-family", Monospace());
        await Expect(form.FxButton("/endpoint")).ToBeVisibleAsync();
        await Expect(form.BindingReferenceButton("/endpoint")).ToHaveCountAsync(0);
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();
    }

    [GeneratedRegex("monospace")]
    private static partial Regex Monospace();

    [GeneratedRegex(@"^@config\(")]
    private static partial Regex ConfigBinding();

    [GeneratedRegex(@"^config\(")]
    private static partial Regex ConfigValue();

    // The resolved document is there but covered: out of the accessibility tree until Reveal.
    private static async Task ExpectCoveredAsync(ConfigurationResolved resolved)
    {
        await Expect(resolved.RevealButton).ToBeVisibleAsync();
        await Expect(resolved.CoveredDocument).ToBeVisibleAsync();
        await Expect(resolved.Document.Content).ToHaveCountAsync(0);
    }

    // The click into the editor leaves the pointer on the document: resting on a binding, it opens the binding's card
    // over the tab links.
    private async Task MovePointerOffBindingsAsync()
    {
        await App.Page.Mouse.MoveAsync(0, 0);
    }
}
