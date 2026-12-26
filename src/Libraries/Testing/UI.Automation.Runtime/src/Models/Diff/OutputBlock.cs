namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A block of changed lines at the first step that has it (OutputRows), with the later steps that have it again or nearly.
internal sealed class OutputBlock(ComparedValue value, LineBlock lines)
{
    public ComparedValue Value { get; } = value;

    public LineBlock Lines { get; } = lines;

    // A toast comes and goes with the time, and another order of generated names is another word that was generated.
    public bool Counts => !Lines.Toast && Lines.Why != OutputChangeReason.Order;

    public List<OutputChangeStep> AlsoIn { get; } = [];

    public List<OutputChangeStep> NearlyIn { get; } = [];
}
