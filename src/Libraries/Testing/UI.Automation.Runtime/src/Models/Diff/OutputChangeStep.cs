using System.Globalization;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A step of a recording as a change names it: Index is the step's own (0 for the preparation), CaseStep the number of the
// case step that it narrates, Occurrence 2 for the second step of one number or title, and Title its title with the
// names of the target and of the run as placeholders.
public sealed record OutputChangeStep(int Index, int? CaseStep, int Occurrence, string Title)
{
    public const string Preparation = "Preparation";

    // "Step 2" by the case step, "Step 2 #2" for its second occurrence, the title of a step without a number, and
    // "Preparation" for what is before the first step.
    public string Label
    {
        get
        {
            var label = this switch
            {
                { Index: 0 } => Preparation,
                { CaseStep: { } number } => string.Create(CultureInfo.InvariantCulture, $"Step {number}"),
                _ => Title,
            };

            return Occurrence > 1 ? string.Create(CultureInfo.InvariantCulture, $"{label} #{Occurrence}") : label;
        }
    }
}
