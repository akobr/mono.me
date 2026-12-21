using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Writes recording-selection.json, the tests a recording run records (Recording:Tests), for the recording script
// (scripts/Record-Tests.ps1). Explicit: it runs only when a filter selects it, with the selection in variables:
// RECORDING_SELECTION Changed (the default; against RECORDING_BASE, origin/main by default), All, Cases (RECORDING_CASES,
// ids of the case system separated by commas, e.g. Testiny's 2 or TC-2) or Area (RECORDING_AREA, a folder of Tests/);
// RECORDING_OUTPUT the file (by default recording-selection.json in the current directory). A [PhoneOnly] test is marked
// for the phone layout, a variant of the JSON models is named by its method and its variant, and a test that only uses
// changed code is shared; Changed also lists the changed declarations that no test reaches (unused). The case system is
// Reporting:CaseSystem of the recording profile's settings (ToolSettings): the cases of the selection are in its
// CanonicalCaseId (an alias of repository mode resolved to its case). With RECORDING_NEEDS it also writes there what the
// run needs (RecordingNeeds: the case system, the systems that publish and the recording store), for the script's checks.
[Explicit]
[Category(PlatformCategories.Narration)]
public sealed class RecordingSelectionUpdate
{
    [Test]
    public async Task WriteRecordingSelection()
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");
        var settings = ToolSettings.Load();
        var caseSystem = ToolSettings.ResolveCaseSystem(settings);
        var selector = new RecordingSelector(fileSystem, repository, caseSystem.CanonicalCaseId);
        var mode = Environment.GetEnvironmentVariable("RECORDING_SELECTION") ?? "Changed";
        var baseRef = Environment.GetEnvironmentVariable("RECORDING_BASE") ?? "origin/main";
        var changed = mode.Equals("changed", StringComparison.OrdinalIgnoreCase) ? selector.Changed(baseRef) : null;
        var selected = mode.ToLowerInvariant() switch
        {
            "changed" => changed!.Tests,
            "all" => selector.All(),
            "cases" => selector.Cases([.. (Environment.GetEnvironmentVariable("RECORDING_CASES") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]),
            "area" => selector.Area(Environment.GetEnvironmentVariable("RECORDING_AREA") ?? throw new InvalidOperationException("RECORDING_AREA names no area.")),
            _ => throw new InvalidOperationException($"RECORDING_SELECTION '{mode}' is not Changed, All, Cases or Area."),
        };

        // A variant by its method and $name; a test taken only because it uses changed code is shared.
        var entries = selected.Select(item => new RecordingSelection.Entry(
            item.Test.MethodName,
            item.Test.Cases,
            item.Test.Area,
            item.Test.SourceHash,
            item.Test.Phone,
            item.Reason,
            $"{RecordingSelector.ProjectFolder}/Tests/{item.Test.File}",
            item.Test.Line,
            item.Test.Variant,
            Shared: !item.Direct));
        var selection = new RecordingSelection(changed is null ? null : baseRef, [.. entries], changed?.Unused);
        var output = Environment.GetEnvironmentVariable("RECORDING_OUTPUT") ?? fileSystem.Path.GetFullPath("recording-selection.json");
        selection.Write(fileSystem, output);

        if (Environment.GetEnvironmentVariable("RECORDING_NEEDS") is { Length: > 0 } needs)
        {
            RecordingNeeds.Of(settings, caseSystem.System, ToolSettings.Providers).Write(fileSystem, needs);
        }

        await Assert.That(fileSystem.File.Exists(output)).IsTrue();
    }
}
