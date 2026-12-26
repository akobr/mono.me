using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// One recording of a test as OutputModelDiff compares it: its output model, and its timeline and input model when they
// are there. The timeline tells which step is which, however they are numbered; the input model tells which texts of the
// output are placeholders. A comparison works without either, and is then less exact.
public sealed record ComparedRecording(OutputModelFile Output, TimelineFile? Timeline = null, InputModelFile? Input = null);
