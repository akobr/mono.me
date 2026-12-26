namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What the output of one step, which both recordings have, shows differently: another page, the blocks that this step is
// the first one to have, those that an earlier step has already (From, Near when only nearly), and the observations with
// lines behind a cut.
internal sealed record OutputRow(
    StepRow Step,
    PageChange? Page,
    IReadOnlyList<OutputBlock> Blocks,
    IReadOnlyList<(OutputChangeStep From, bool Near)> Again,
    IReadOnlyList<string> Cut)
{
    public bool IsEmpty => Page is null && Blocks.Count + Again.Count + Cut.Count == 0;
}
