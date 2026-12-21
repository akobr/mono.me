namespace _42.Testing.UI.Automation.Runtime.Settings;

// The Output section: the input and output models of each attempt, input.json (the test's model as declared, its
// placeholders and the facts of the run) and output.json (per step what the product answered: commands, ARIA snapshots,
// observed values), normalized so that two runs of one commit compare equal. A recorded attempt keeps both files
// whatever Keep says, because its set is published with them.
public sealed class OutputSettings
{
    public bool Enabled { get; set; } = true;

    // When an attempt that is not recorded keeps the two files, as Execution:Trace.
    public ArtifactPolicy Keep { get; set; } = ArtifactPolicy.Always;

    // The ARIA snapshot of the scope's page at the end of each step, with its path.
    public bool AriaSnapshots { get; set; }

    // The locator of the snapshot; body when it matches nothing.
    public string AriaRoot { get; set; } = "main";

    // The lines an array of an observation keeps.
    public int MaxLines { get; set; } = 200;

    // The characters a line or a string keeps.
    public int MaxValueLength { get; set; } = 2000;

    // The suite's patterns, applied after the placeholders, <time> and <guid>. The highest layer that gives an entry
    // gives the whole list, as for Users:Pool.
    public IReadOnlyList<OutputNormalizer> Normalize { get; set; } = [];
}
