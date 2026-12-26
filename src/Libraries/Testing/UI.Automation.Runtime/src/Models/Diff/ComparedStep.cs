namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A step of one recording for the comparison, its texts normalised: Step names it, Number is what it pairs by when the
// likeness of the steps is not known ("step:2", "step:2#2" for the second step 2, "title:…" without a number of the
// case, "preparation"), Expected the expected result of its case step, and Events its actions and checks.
internal sealed record ComparedStep(OutputChangeStep Step, string Number, string Expected, IReadOnlyList<ComparedEvent> Events)
{
    public bool IsPreparation => Step.Index == 0;
}
