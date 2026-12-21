using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.Models;

// One step of an output model: Index 0 is the preparation before the first step, then the index of the test's step
// (RecordedStep.Index, the timeline's), its number in the linked case, its title, and its observations by name.
public sealed record OutputStep(int Index, int? CaseStep, string Title, JsonObject Observations);
